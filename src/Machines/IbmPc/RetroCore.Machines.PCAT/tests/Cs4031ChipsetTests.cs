//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The CS4031 chipset model against its data sheet (CS4031 CHIPSet, Revision 1.0, May 1993):
    /// the index/data protocol, the DRAM decode and how a BIOS sizes memory with it, interleave,
    /// shadow RAM, ROMCS# and the A20 gate.
    /// </summary>
    [TestFixture]
    public class Cs4031ChipsetTests
    {
        private static readonly byte[] Rom = MakeRom();

        /// <summary>
        /// Port 22h must be written before each access to 23h; a second access without it is ignored (p.28).
        /// </summary>
        [Test]
        public void DataPort_NeedsTheIndexBeforeEveryAccess()
        {
            Cs4031Chipset chip = Chip(Cs4031DramDepth.Deep1M);

            Write(chip, 0x14, 0x05);
            chip.WritePort(0x23, 0x07);   // no index: ignored
            Assert.That(Read(chip, 0x14), Is.EqualTo((byte)0x05));

            chip.WritePort(0x22, 0x14);
            Assert.That(chip.ReadPort(0x23), Is.EqualTo((byte)0x05));
            Assert.That(chip.ReadPort(0x23), Is.EqualTo((byte)0xFF), "the second read without an index is ignored");
        }

        /// <summary>
        /// Every SIMM layout of the board fills only banks 0 and 1, the two its AMI BIOS sizes,
        /// and holds the memory asked for; 64 MB, which needs four banks, is refused.
        /// </summary>
        /// <remarks>
        /// The BIOS only ever writes 00 to index 13h, the type of banks 2 and 3 (POST log of
        /// 2026-11-09, see <see cref="Cs4031Chipset.BanksForMegabytes"/>).
        /// </remarks>
        /// <param name="megabytes">
        /// The DRAM asked for.
        /// </param>
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(4)]
        [TestCase(8)]
        [TestCase(16)]
        [TestCase(32)]
        public void BanksForMegabytes_FillsOnlyTheTwoBanksTheBiosSizes(int megabytes)
        {
            Cs4031DramDepth[] banks = Cs4031Chipset.BanksForMegabytes(megabytes);
            Assert.That(banks.Length, Is.LessThanOrEqualTo(2), megabytes + " MB must fit banks 0 and 1");
            Assert.That(Cs4031Chipset.ExtendedKb(banks), Is.EqualTo(megabytes * 1024 - 1024), "the banks hold " + megabytes + " MB");
        }

        /// <summary>
        /// 64 MB needs four banks of 4M chips, which the board's BIOS does not size, so it is refused.
        /// </summary>
        [Test]
        public void BanksForMegabytes_Refuses64Mb()
        {
            Assert.Throws<ArgumentException>(() => Cs4031Chipset.BanksForMegabytes(64));
        }

        /// <summary>
        /// The defaults the register pages give: 05h = 05h, 1Bh = 60h, the others 00h.
        /// </summary>
        [Test]
        public void Reset_SetsTheDataSheetDefaults()
        {
            Cs4031Chipset chip = Chip(Cs4031DramDepth.Deep1M);

            Assert.That(Read(chip, 0x05), Is.EqualTo((byte)0x05));
            Assert.That(Read(chip, 0x1B), Is.EqualTo((byte)0x60));
            Assert.That(Read(chip, 0x12), Is.EqualTo((byte)0x00));
            Assert.That(Read(chip, 0x09), Is.EqualTo((byte)0x00));
        }

        /// <summary>
        /// At power-up the DRAM does not appear in the map (p.62); the ROM answers at F0000 and
        /// E0000 (1Bh = 60h) and at the top 64 KB of the space.
        /// </summary>
        [Test]
        public void PowerUp_NoDram_TheRomAnswersWhereRomcsSelectsIt()
        {
            Cs4031Chipset chip = Chip(Cs4031DramDepth.Deep1M);

            chip.WriteByte(0x00001000, 0x12);
            Assert.That(chip.ReadByte(0x00001000), Is.EqualTo((byte)0xFF), "no DRAM, nothing on the ISA bus");
            Assert.That(chip.ReadByte(0x000FFFF0), Is.EqualTo(Rom[0xFFF0]));
            Assert.That(chip.ReadByte(0x000E1234), Is.EqualTo(Rom[0x1234]), "E0000 is selected too; a 64 KB ROM repeats");
            Assert.That(chip.ReadByte(0xFFFFFFF0), Is.EqualTo(Rom[0xFFF0]), "the reset vector");
            Assert.That(chip.ReadByte(0x000D0000), Is.EqualTo((byte)0xFF), "D0000 is not selected by default");
        }

        /// <summary>
        /// One bank of 1M deep chips programmed as such at 0: 4 MB of distinct cells, nothing above.
        /// </summary>
        [Test]
        public void OneBankOf1MChips_Decodes4MB()
        {
            Cs4031Chipset chip = Chip(Cs4031DramDepth.Deep1M);
            Write(chip, 0x12, 0x02);

            chip.WriteByte(0x00000000, 0x11);
            chip.WriteByte(0x00100000, 0x22);
            chip.WriteByte(0x003FFFFF, 0x33);
            chip.WriteByte(0x00400000, 0x44);

            Assert.That(chip.ReadByte(0x00000000), Is.EqualTo((byte)0x11));
            Assert.That(chip.ReadByte(0x00100000), Is.EqualTo((byte)0x22));
            Assert.That(chip.ReadByte(0x003FFFFF), Is.EqualTo((byte)0x33));
            Assert.That(chip.ReadByte(0x00400000), Is.EqualTo((byte)0xFF), "above the bank is the empty ISA bus");
        }

        /// <summary>
        /// Every byte of a 1M bank is its own cell: a pattern written over the whole bank reads back.
        /// </summary>
        [Test]
        public void OneBankOf1MChips_EveryByteIsItsOwnCell()
        {
            Cs4031Chipset chip = Chip(Cs4031DramDepth.Deep1M);
            Write(chip, 0x12, 0x02);
            Write(chip, 0x18, 0x03);
            Write(chip, 0x19, 0x7F);
            Write(chip, 0x1A, 0x7F);

            for (uint a = 0; a < 0x400000; a++)
            {
                chip.WriteByte(a, (byte)(a ^ (a >> 8) ^ (a >> 16)));
            }
            int wrong = 0;
            for (uint a = 0; a < 0x400000; a++)
            {
                if (chip.ReadByte(a) != (byte)(a ^ (a >> 8) ^ (a >> 16)))
                {
                    wrong++;
                }
            }
            Assert.That(wrong, Is.EqualTo(0));
        }

        /// <summary>
        /// Sizing: 256K deep chips programmed as 1M deep. The chips have no MA9, so column A11
        /// and row A21 are lost and the cells repeat (p.65).
        /// </summary>
        [Test]
        public void Chips256K_ProgrammedAs1M_RepeatOnA11AndA21()
        {
            Cs4031Chipset chip = Chip(Cs4031DramDepth.Deep256K);
            Write(chip, 0x12, 0x02);

            chip.WriteByte(0x00000004, 0x5A);

            Assert.That(chip.ReadByte(0x00000804), Is.EqualTo((byte)0x5A), "A11 (MA9 of the column) is lost");
            Assert.That(chip.ReadByte(0x00200004), Is.EqualTo((byte)0x5A), "A21 (MA9 of the row) is lost");
            Assert.That(chip.ReadByte(0x00100004), Is.Not.EqualTo((byte)0x5A), "A20 is row MA0, which the chips have");
        }

        /// <summary>
        /// The same 256K chips programmed as 256K: 1 MB, no repeats inside it.
        /// </summary>
        [Test]
        public void Chips256K_ProgrammedAs256K_Decode1MBWithoutRepeats()
        {
            Cs4031Chipset chip = Chip(Cs4031DramDepth.Deep256K);
            Write(chip, 0x12, 0x01);

            chip.WriteByte(0x00000004, 0x5A);
            chip.WriteByte(0x00000804, 0xA5);

            Assert.That(chip.ReadByte(0x00000004), Is.EqualTo((byte)0x5A));
            Assert.That(chip.ReadByte(0x00000804), Is.EqualTo((byte)0xA5));
            Assert.That(chip.ReadByte(0x00100004), Is.EqualTo((byte)0xFF), "the bank ends at 1 MB");
        }

        /// <summary>
        /// Two banks of 256K chips interleaved at the same start: bank 0 takes the even 2 KB
        /// pages, bank 1 the odd ones (A11), 2 MB in all (p.59-60).
        /// </summary>
        [Test]
        public void TwoBanksInterleaved_AlternatePagesAnd2MB()
        {
            Cs4031Chipset chip = new Cs4031Chipset(new[] { Cs4031DramDepth.Deep256K, Cs4031DramDepth.Deep256K });
            chip.SetBiosRom(Rom);
            Write(chip, 0x12, 0x11);
            Write(chip, 0x11, 0x03);

            // 640K to 1M is left out: with the shadow registers at 0 it is the ISA bus's.
            for (uint a = 0; a < 0x200000; a += 0x400)
            {
                if (a < 0xA0000 || a > 0xFFFFF)
                {
                    chip.WriteByte(a, (byte)(a >> 10));
                }
            }
            int wrong = 0;
            for (uint a = 0; a < 0x200000; a += 0x400)
            {
                if ((a < 0xA0000 || a > 0xFFFFF) && chip.ReadByte(a) != (byte)(a >> 10))
                {
                    wrong++;
                }
            }
            Assert.That(wrong, Is.EqualTo(0), "2 MB of distinct cells");

            // Without interleave bank 1 alone at 0 would repeat bank 0's address: turn bank 0
            // off and the odd pages are all that is left.
            Write(chip, 0x12, 0x10);
            Assert.That(chip.ReadByte(0x00000800), Is.EqualTo((byte)0x02), "page 1 is bank 1's");
            Assert.That(chip.ReadByte(0x00000000), Is.EqualTo((byte)0xFF), "page 0 was bank 0's");
        }

        /// <summary>
        /// The starting address moves a bank: a 1 MB bank of 256K chips at 2 MB.
        /// </summary>
        [Test]
        public void StartingAddress_PlacesTheBank()
        {
            Cs4031Chipset chip = Chip(Cs4031DramDepth.Deep256K);
            Write(chip, 0x12, 0x01);
            Write(chip, 0x14, 0x02);

            chip.WriteByte(0x00200010, 0x77);

            Assert.That(chip.ReadByte(0x00200010), Is.EqualTo((byte)0x77));
            Assert.That(chip.ReadByte(0x00000010), Is.EqualTo((byte)0xFF), "nothing at 0 any more");
        }

        /// <summary>
        /// Shadow RAM: F0000 reads the ROM until 19h bit 6 is set; 1Ah bit 6 alone lets writes reach
        /// the DRAM underneath (p.36), which is how a BIOS copies itself into shadow RAM.
        /// </summary>
        [Test]
        public void Shadow_SeparateReadAndWriteEnables()
        {
            Cs4031Chipset chip = Chip(Cs4031DramDepth.Deep1M);
            Write(chip, 0x12, 0x02);

            chip.WriteByte(0x000F0010, 0x99);
            Assert.That(chip.ReadByte(0x000F0010), Is.EqualTo(Rom[0x0010]), "no shadow: the write went to the ISA bus, the read is the ROM");

            Write(chip, 0x1A, 0x40);
            chip.WriteByte(0x000F0010, 0x99);
            Assert.That(chip.ReadByte(0x000F0010), Is.EqualTo(Rom[0x0010]), "writes reach the DRAM, reads still come from the ROM");

            Write(chip, 0x19, 0x40);
            Assert.That(chip.ReadByte(0x000F0010), Is.EqualTo((byte)0x99), "reads from the DRAM");
        }

        /// <summary>
        /// A0000-BFFFF goes to the video card unless 18h bit 0 or 1 gives it to the DRAM (p.35).
        /// </summary>
        [Test]
        public void VideoArea_GoesToTheCardUnlessShadowed()
        {
            Cs4031Chipset chip = Chip(Cs4031DramDepth.Deep1M);
            FakeIsaMemory video = new FakeIsaMemory(0xA0000, 0xBFFFF);
            chip.SetIsaMemory(video, Array.Empty<byte>(), 0);
            Write(chip, 0x12, 0x02);

            chip.WriteByte(0x000B8000, 0x41);
            Assert.That(video.Data[0x18000], Is.EqualTo((byte)0x41), "the card got the write");

            Write(chip, 0x18, 0x02);
            chip.WriteByte(0x000B8000, 0x42);
            Assert.That(video.Data[0x18000], Is.EqualTo((byte)0x41), "the card did not");
            Assert.That(chip.ReadByte(0x000B8000), Is.EqualTo((byte)0x42), "the DRAM did");
        }

        /// <summary>
        /// The ROM on an ISA card (the video BIOS at C0000) answers when no DRAM and no ROMCS# take
        /// the cycle.
        /// </summary>
        [Test]
        public void CardRom_AnswersOnTheIsaBus()
        {
            Cs4031Chipset chip = Chip(Cs4031DramDepth.Deep1M);
            byte[] cardRom = new byte[0x8000];
            cardRom[0] = 0x55;
            cardRom[1] = 0xAA;
            chip.SetIsaMemory(null, cardRom, 0xC0000);

            Assert.That(chip.ReadByte(0x000C0000), Is.EqualTo((byte)0x55));
            Assert.That(chip.ReadByte(0x000C0001), Is.EqualTo((byte)0xAA));
            Assert.That(chip.ReadByte(0x000C8000), Is.EqualTo((byte)0xFF));
        }

        /// <summary>
        /// A26-A20 are compared, A27-A30 are not inputs (pin list), so the DRAM repeats every
        /// 128 MB; with A31 high the cycle is not the DRAM's.
        /// </summary>
        [Test]
        public void Decode_RepeatsEvery128MB_AndNotWithA31()
        {
            Cs4031Chipset chip = Chip(Cs4031DramDepth.Deep1M);
            Write(chip, 0x12, 0x02);

            chip.WriteByte(0x00000020, 0x3C);

            Assert.That(chip.ReadByte(0x08000020), Is.EqualTo((byte)0x3C));
            Assert.That(chip.ReadByte(0x80000020), Is.EqualTo((byte)0xFF));
        }

        /// <summary>
        /// A bank programmed with a type but holding no SIMM still takes the cycle; nothing drives
        /// the data lines.
        /// </summary>
        [Test]
        public void EmptyBank_TakesTheCycle_ReadsFloat()
        {
            Cs4031Chipset chip = new Cs4031Chipset(new[] { Cs4031DramDepth.None, Cs4031DramDepth.Deep1M });
            chip.SetBiosRom(Rom);
            Write(chip, 0x12, 0x02);

            chip.WriteByte(0x00000100, 0x12);

            Assert.That(chip.ReadByte(0x00000100), Is.EqualTo((byte)0xFF));
        }

        /// <summary>
        /// Two banks that decode the same address on a read are not modelled and must be seen.
        /// </summary>
        [Test]
        public void TwoBanksOnOneAddress_ReadThrows()
        {
            Cs4031Chipset chip = new Cs4031Chipset(new[] { Cs4031DramDepth.Deep1M, Cs4031DramDepth.Deep1M });
            chip.SetBiosRom(Rom);
            Write(chip, 0x12, 0x22);

            Assert.Throws<InvalidOperationException>(() => chip.ReadByte(0x00000000));
        }

        /// <summary>
        /// The page tables the CPU reads and writes plain memory through straight
        /// (IPagedMemoryDevice) agree with ReadByte and WriteByte on every page, for a bank with
        /// shadow RAM and the video area on the card, an empty bank, and two banks on one address
        /// (whose pages must be left out so the read still fails loudly and the write reaches both).
        /// </summary>
        /// <param name="setup">
        /// Which board to build (see <see cref="PagedBoard"/>).
        /// </param>
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void DirectPageTables_GiveWhatReadByteAndWriteByteGive(int setup)
        {
            Cs4031Chipset byBus = PagedBoard(setup);
            Cs4031Chipset byTable = PagedBoard(setup);
            IPagedMemoryDevice table = byTable;
            int pages = table.DirectReadPages.Length;
            uint pageBytes = 1u << table.DirectPageShift;
            int straightReads = 0;
            int straightWrites = 0;

            // Write a pattern into every page, one chip through WriteByte, the other through the
            // write table where it has a page and through WriteByte where it has none.
            for (int p = 0; p < pages; p++)
            {
                uint address = (uint)p * pageBytes + (uint)(p % 7) * 3u;
                byte value = (byte)(p * 13 + 1);
                byBus.WriteByte(address, value);
                byte[]? cells = table.DirectWritePages[p];
                if (cells != null)
                {
                    cells[table.DirectWritePageBase[p] + (int)(address & (pageBytes - 1))] = value;
                    straightWrites++;
                }
                else
                {
                    byTable.WriteByte(address, value);
                }
            }

            for (int p = 0; p < pages; p++)
            {
                uint address = (uint)p * pageBytes + (uint)(p % 7) * 3u;
                Assert.That(byTable.PeekByte(address), Is.EqualTo(byBus.PeekByte(address)), "page " + p + ": the same byte stored");
                byte[]? cells = table.DirectReadPages[p];
                if (cells != null)
                {
                    straightReads++;
                    Assert.That(cells[table.DirectReadPageBase[p] + (int)(address & (pageBytes - 1))], Is.EqualTo(byBus.ReadByte(address)), "page " + p + ": a straight read gives what ReadByte gives");
                    Assert.That(cells[table.DirectReadPageBase[p] + (int)(address & (pageBytes - 1))], Is.EqualTo(byBus.ReadByte(address | 0x08000000u)), "page " + p + ": and its 128 MB mirror");
                }
            }
            if (setup != 2)
            {
                Assert.That(straightReads, Is.GreaterThan(0), "some pages are plain DRAM");
                Assert.That(straightWrites, Is.GreaterThan(0));
            }
            Assert.That(table.DirectReadPages[0xF0000 >> table.DirectPageShift], Is.Null, "F0000 reads the ROM: not in the table");
            Assert.That(table.DirectReadPages[0xB8000 >> table.DirectPageShift], Is.Null, "B8000 is the card's: not in the table");
            if (setup == 2)
            {
                Assert.That(table.DirectReadPages[0], Is.Null, "two banks drive page 0: not in the read table");
                Assert.That(table.DirectWritePages[0], Is.Null, "two banks take page 0: not in the write table");
                Assert.Throws<InvalidOperationException>(() => byBus.ReadByte(0x00000000), "so the read still fails loudly");
            }
        }

        /// <summary>
        /// The A20M# pin floats high until 09h bit 4; then port 92h bit 1, ORed with the keyboard
        /// GATEA20 flip-flop when 09h bit 5 is set (p.44, p.47, p.57).
        /// </summary>
        [Test]
        public void A20_FollowsIndex09AndItsTwoSources()
        {
            Cs4031Chipset chip = Chip(Cs4031DramDepth.Deep1M);
            int changes = 0;
            chip.OnA20InputsChanged += () => changes++;

            Assert.That(chip.A20LineHigh(port92GateA20: false), Is.True, "the pull-up holds A20M# high");

            Write(chip, 0x09, 0x10);
            Assert.That(chip.A20LineHigh(port92GateA20: false), Is.False, "port 92h alone, bit 1 low");
            Assert.That(chip.A20LineHigh(port92GateA20: true), Is.True);

            Write(chip, 0x09, 0x30);
            Assert.That(chip.A20LineHigh(port92GateA20: false), Is.True, "the keyboard flip-flop powers up high");
            chip.OnKeyboardControllerGateA20(false);
            Assert.That(chip.A20LineHigh(port92GateA20: false), Is.False);
            Assert.That(changes, Is.EqualTo(3), "two 09h changes and one flip-flop change");
        }

        /// <summary>
        /// Index 1Ch bit 7 holds back the D1 command, its data byte and the FF that follows, and
        /// the pulse commands; everything else reaches the 8042 (p.57, "This will block all three
        /// writes in the typical sequence").
        /// </summary>
        [Test]
        public void Index1C_Bit7_HoldsBackTheGateA20Sequence()
        {
            Cs4031Chipset chip = Chip(Cs4031DramDepth.Deep1M);
            FakeKeyboardController kbc = new FakeKeyboardController();
            chip.SetKeyboardController(kbc);
            Write(chip, 0x1C, 0x80);

            chip.KeyboardPorts.WritePort(0x64, 0xD1);
            chip.KeyboardPorts.WritePort(0x60, 0xDF);
            chip.KeyboardPorts.WritePort(0x64, 0xFF);
            chip.KeyboardPorts.WritePort(0x64, 0xFF);
            chip.KeyboardPorts.WritePort(0x64, 0xFE);
            chip.KeyboardPorts.WritePort(0x64, 0xF3);
            chip.KeyboardPorts.WritePort(0x64, 0xAA);
            chip.KeyboardPorts.WritePort(0x60, 0xED);

            Assert.That(kbc.Log, Is.EqualTo("64:FF 64:F3 64:AA 60:ED "),
                "D1, its data and the first FF are held back, the second FF goes through; FE is held back, F3 and the rest are not");
        }

        /// <summary>
        /// A command between D1 and its data byte ends the hold: "If another (non-D1) command
        /// occurs before port 60 is written, the next port 60 write is not blocked" (p.57).
        /// </summary>
        [Test]
        public void Index1C_Bit7_AnotherCommandAfterD1_LetsPort60Through()
        {
            Cs4031Chipset chip = Chip(Cs4031DramDepth.Deep1M);
            FakeKeyboardController kbc = new FakeKeyboardController();
            chip.SetKeyboardController(kbc);
            Write(chip, 0x1C, 0x80);

            chip.KeyboardPorts.WritePort(0x64, 0xD1);
            chip.KeyboardPorts.WritePort(0x64, 0x20);
            chip.KeyboardPorts.WritePort(0x60, 0x45);

            Assert.That(kbc.Log, Is.EqualTo("64:20 60:45 "));
        }

        /// <summary>
        /// Without bit 7 every write reaches the 8042, and reads always do.
        /// </summary>
        [Test]
        public void Index1C_Bit7Clear_EveryWriteReachesThe8042()
        {
            Cs4031Chipset chip = Chip(Cs4031DramDepth.Deep1M);
            FakeKeyboardController kbc = new FakeKeyboardController();
            chip.SetKeyboardController(kbc);
            Write(chip, 0x1C, 0x30);

            chip.KeyboardPorts.WritePort(0x64, 0xD1);
            chip.KeyboardPorts.WritePort(0x60, 0xDF);
            chip.KeyboardPorts.WritePort(0x64, 0xFF);

            Assert.That(kbc.Log, Is.EqualTo("64:D1 60:DF 64:FF "));
            Assert.That(chip.KeyboardPorts.ReadPort(0x64), Is.EqualTo((byte)0x1C));
            Assert.That(chip.KeyboardPorts.IsMappedPort(0x61), Is.False, "61h is Port B");
        }

        /// <summary>
        /// Index 1Ch bit 5: the D1 data byte bit 1 sets the keyboard GATEA20 flip-flop, AAh and
        /// the Fx codes with bit 1 clear push it high, and the 8042's own pin is ignored (p.36, p.57).
        /// </summary>
        [Test]
        public void Index1C_Bit5_CommandsDriveTheKeyboardGateA20()
        {
            Cs4031Chipset chip = Chip(Cs4031DramDepth.Deep1M);
            chip.SetKeyboardController(new FakeKeyboardController());
            Write(chip, 0x09, 0x30);
            Write(chip, 0x1C, 0x20);

            chip.KeyboardPorts.WritePort(0x64, 0xD1);
            chip.KeyboardPorts.WritePort(0x60, 0xDD);
            Assert.That(chip.A20LineHigh(port92GateA20: false), Is.False, "D1 data DDh, bit 1 low");

            chip.OnKeyboardControllerGateA20(true);
            Assert.That(chip.A20LineHigh(port92GateA20: false), Is.False, "the 8042 pin is ignored while emulated");

            chip.KeyboardPorts.WritePort(0x64, 0xFD);
            Assert.That(chip.A20LineHigh(port92GateA20: false), Is.True, "FD pushes GATEA20 high");

            chip.KeyboardPorts.WritePort(0x64, 0xD1);
            chip.KeyboardPorts.WritePort(0x60, 0xDD);
            chip.KeyboardPorts.WritePort(0x64, 0xAA);
            Assert.That(chip.A20LineHigh(port92GateA20: false), Is.True, "AA: GATEA20 goes high");

            // Bit 5 clear: commands are ignored and the 8042 pin counts again.
            Write(chip, 0x1C, 0x00);
            chip.KeyboardPorts.WritePort(0x64, 0xD1);
            chip.KeyboardPorts.WritePort(0x60, 0xDD);
            Assert.That(chip.A20LineHigh(port92GateA20: false), Is.True);
            chip.OnKeyboardControllerGateA20(false);
            Assert.That(chip.A20LineHigh(port92GateA20: false), Is.False);
        }

        /// <summary>
        /// Index 1Ch bit 4: "All even command codes cause KBRST#", and a D1 data byte with bit 0
        /// low pulls it too; each is a soft reset of the CPU (p.36, p.57).
        /// </summary>
        [Test]
        public void Index1C_Bit4_EmulatedKbrstResetsTheCpu()
        {
            Cs4031Chipset chip = Chip(Cs4031DramDepth.Deep1M);
            chip.SetKeyboardController(new FakeKeyboardController());
            int resets = 0;
            chip.OnSoftResetRequested += () => resets++;

            chip.KeyboardPorts.WritePort(0x64, 0xFE);
            Assert.That(resets, Is.EqualTo(0), "bit 4 clear: the 8042 does the reset");
            Assert.That(chip.KeyboardResetEmulated, Is.False);

            Write(chip, 0x1C, 0x10);
            Assert.That(chip.KeyboardResetEmulated, Is.True);
            chip.KeyboardPorts.WritePort(0x64, 0xFE);
            chip.KeyboardPorts.WritePort(0x64, 0xFF);
            chip.KeyboardPorts.WritePort(0x64, 0xF1);
            Assert.That(resets, Is.EqualTo(1), "FE resets; FF and F1 (odd) do not");

            chip.KeyboardPorts.WritePort(0x64, 0xD1);
            chip.KeyboardPorts.WritePort(0x60, 0xDE);
            Assert.That(resets, Is.EqualTo(2), "D1 data with bit 0 low");
        }

        private static Cs4031Chipset Chip(Cs4031DramDepth bank0)
        {
            Cs4031Chipset chip = new Cs4031Chipset(new[] { bank0 });
            chip.SetBiosRom(Rom);
            return chip;
        }

        // 0: one bank of 1M chips, shadow write only at F0000, the video area on a card.
        // 1: an empty bank 0 and a 1M bank 1. 2: two 1M banks decoding the same addresses.
        private static Cs4031Chipset PagedBoard(int setup)
        {
            Cs4031Chipset chip;
            switch (setup)
            {
                case 0:
                    chip = Chip(Cs4031DramDepth.Deep1M);
                    chip.SetIsaMemory(new FakeIsaMemory(0xA0000, 0xBFFFF), Array.Empty<byte>(), 0);
                    Write(chip, 0x12, 0x02);
                    Write(chip, 0x1A, 0x40);
                    break;
                case 1:
                    chip = new Cs4031Chipset(new[] { Cs4031DramDepth.None, Cs4031DramDepth.Deep1M });
                    chip.SetBiosRom(Rom);
                    Write(chip, 0x12, 0x02);
                    break;
                default:
                    chip = new Cs4031Chipset(new[] { Cs4031DramDepth.Deep1M, Cs4031DramDepth.Deep1M });
                    chip.SetBiosRom(Rom);
                    Write(chip, 0x12, 0x22);
                    break;
            }
            return chip;
        }

        private static void Write(Cs4031Chipset chip, byte index, byte value)
        {
            chip.WritePort(0x22, index);
            chip.WritePort(0x23, value);
        }

        private static byte Read(Cs4031Chipset chip, byte index)
        {
            chip.WritePort(0x22, index);
            return chip.ReadPort(0x23);
        }

        private static byte[] MakeRom()
        {
            byte[] rom = new byte[0x10000];
            for (int i = 0; i < rom.Length; i++)
            {
                rom[i] = (byte)(i * 7 + 3);
            }
            return rom;
        }

        // Stands for the 8042: records each write it is given, reads 1Ch.
        private sealed class FakeKeyboardController : IIODevice
        {
            public string Log { get; private set; } = string.Empty;

            public uint StartPort => 0x60;

            public uint EndPort => 0x64;

            public string Name => "fake 8042";

            public string ChipType => "fake";

            public bool IsEnabled { get; set; } = true;

            public bool IsMappedPort(uint port) => port == 0x60 || port == 0x64;

            public byte ReadPort(uint port) => 0x1C;

            public void WritePort(uint port, byte value) => Log += port.ToString("X2") + ":" + value.ToString("X2") + " ";

            public void Reset()
            {
            }
        }

        // A plain memory device on the ISA bus, standing for the video card's aperture.
        private sealed class FakeIsaMemory : IMemoryDevice
        {
            public FakeIsaMemory(uint start, uint end)
            {
                StartAddress = start;
                EndAddress = end;
                Data = new byte[end - start + 1];
            }

            public byte[] Data { get; }

            public uint StartAddress { get; }

            public uint EndAddress { get; }

            public uint Size => EndAddress - StartAddress + 1;

            public ushort MemoryType { get; set; }

            public string Name => "fake ISA memory";

            public string ChipType => "fake";

            public bool IsEnabled { get; set; } = true;

            public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;

            public byte ReadByte(uint address) => Data[address - StartAddress];

            public void WriteByte(uint address, byte value) => Data[address - StartAddress] = value;

            public void Reset()
            {
            }
        }
    }
}
