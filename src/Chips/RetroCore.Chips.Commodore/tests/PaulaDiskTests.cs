//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Tests
{
    /// <summary>
    /// Bits from and to the disk: Amiga Hardware Reference Manual, chapter 8.
    /// </summary>
    [TestFixture]
    public class PaulaDiskTests
    {
        private const int DiskOn = 0x8210;
        private const int Fast = 0x8100;
        private const int WordSync = 0x8400;
        private const int MsbSync = 0x8200;
        private const int BlockDone = 1 << 1;
        private const int SyncFound = 1 << 12;
        private const int Sync = 0x4489;
        private const uint Buffer = 0x2000;

        private static ChipSet Create(int diskControl = Fast)
        {
            ChipSet set = new ChipSet();
            set.Set(AmigaRegister.DMACON, DiskOn);
            set.Set(AmigaRegister.ADKCON, diskControl | Fast);
            set.Set(AmigaRegister.DSKSYNC, Sync);
            set.SetPointer(AmigaRegister.DSKPTH, Buffer);
            set.Set(AmigaRegister.INTREQ, 0x7FFF);
            return set;
        }

        private static void StartTransfer(ChipSet set, int length)
        {
            set.Set(AmigaRegister.DSKLEN, 0x4000);
            set.Set(AmigaRegister.DSKLEN, length);
            set.Set(AmigaRegister.DSKLEN, length);
        }

        private static int Requests(ChipSet set) => set.Get(AmigaRegister.INTREQR) & (BlockDone | SyncFound);

        // A turning drive: one cell every 7 colour clocks. Returns what Paula writes, '-' where it reads.
        private static string Turn(ChipSet set, int bits, int count)
        {
            StringBuilder written = new StringBuilder();
            for (int i = count - 1; i >= 0; i--)
            {
                if (set.Paula.DiskWriteBit(out bool one)) written.Append(one ? '1' : '0');
                else
                {
                    written.Append('-');
                    set.Paula.DiskBit(((bits >> i) & 1) != 0);
                }
                set.Clock(7);
            }
            return written.ToString();
        }

        private static void Words(ChipSet set, params int[] words)
        {
            for (int i = 0; i < words.Length; i++) Turn(set, words[i], 16);
        }

        private static int[] Memory(ChipSet set, int count)
        {
            int[] words = new int[count];
            for (int i = 0; i < count; i++) words[i] = set.Peek(Buffer + (uint)(i * 2));
            return words;
        }

        [Test]
        public void Transfer_StartsAtTheSecondWriteOfTheLength()
        {
            ChipSet set = Create();
            set.Set(AmigaRegister.DSKLEN, 0x8010);
            Words(set, 0x1111, 0x2222);
            set.Clock(227);
            Assert.That(Memory(set, 2), Is.EqualTo(new[] { 0, 0 }), "one write");
            Assert.That(set.Get(AmigaRegister.DSKBYTR) & 0x4000, Is.EqualTo(0x4000), "DMAON mirrors the enable bit of DSKLEN (Hardware Reference Manual, page 278)");
            set.Set(AmigaRegister.DSKLEN, 0x8010);
            Assert.That(set.Get(AmigaRegister.DSKBYTR) & 0x4000, Is.EqualTo(0x4000));
            Words(set, 0x3333, 0x4444);
            set.Clock(227);
            Assert.That(Memory(set, 3), Is.EqualTo(new[] { 0x3333, 0x4444, 0 }), "two writes");
            Assert.That(Requests(set), Is.Zero, "not done yet");
        }

        [Test]
        public void ReadWithWordSync_StoresFromTheWordAfterTheMatch_AtAnyBitPosition()
        {
            ChipSet set = Create(WordSync);
            StartTransfer(set, 0x8010);
            Words(set, 0xAAAA);
            Turn(set, 0b01010, 5);
            Words(set, Sync, Sync, 0x552A, 0xAAA5);
            set.Clock(227);
            Assert.That(Memory(set, 4), Is.EqualTo(new[] { Sync, 0x552A, 0xAAA5, 0 }));
        }

        [Test]
        public void ReadWithWordSync_LinesUpAgainAtALaterMatch()
        {
            ChipSet set = Create(WordSync);
            StartTransfer(set, 0x8010);
            Words(set, Sync, 0x552A);
            Turn(set, 0b010, 3);
            Words(set, Sync, 0x2AAA);
            set.Clock(227);
            // The match comes 3 bits into the next word, so that word is stored across the join first.
            int joined = (0b010 << 13) | (Sync >> 3);
            Assert.That(Memory(set, 4), Is.EqualTo(new[] { 0x552A, joined, 0x2AAA, 0 }));
        }

        [Test]
        public void ReadWithoutWordSync_DoesNotLineUp()
        {
            ChipSet set = Create();
            StartTransfer(set, 0x8010);
            Turn(set, 0b101, 3);
            Words(set, Sync, Sync);
            set.Clock(227);
            Assert.That(Memory(set, 2), Is.EqualTo(new[] { 0xA000 | (Sync >> 3), ((Sync & 7) << 13) | (Sync >> 3) }));
        }

        // "The last word may not arrive" (chapter 8, DSKLEN). The words are whole 105, 217 and 329 clocks
        // after the start. Start at count $20 of line 100: line 101 at $86 for the third, and only the
        // first word has had its slot, so the buffer is not empty. Start at $B0: line 102 at $33, both
        // words are gone and the third finds the buffer empty.
        [TestCase(0x20, true)]
        [TestCase(0xB0, false)]
        public void Read_EndsWithTheBlockInterrupt_AndCanLoseTheLastWord(int startCount, bool arrives)
        {
            ChipSet set = Create();
            set.RunTo(100, startCount);
            StartTransfer(set, 0x8003);
            Words(set, 0x1111, 0x2222);
            Assert.That(Requests(set), Is.Zero);
            Words(set, 0x3333, 0x4444, 0x5555, 0x6666);
            Assert.That(Requests(set), Is.EqualTo(BlockDone));
            Assert.That(Memory(set, 4), Is.EqualTo(new[] { 0x1111, 0x2222, arrives ? 0x3333 : 0, 0 }));
            Assert.That(set.Get(AmigaRegister.DSKBYTR) & 0x4000, Is.EqualTo(0x4000), "until DSKLEN is cleared");
            set.Set(AmigaRegister.DSKLEN, 0x4000);
            Assert.That(set.Get(AmigaRegister.DSKBYTR) & 0x4000, Is.Zero);
        }

        [Test]
        public void SyncInterrupt_ComesOnceForEachMatch_WithoutATransfer()
        {
            ChipSet set = Create();
            Words(set, 0xAAAA);
            Turn(set, Sync >> 1, 15);
            Assert.That(Requests(set), Is.Zero);
            set.Paula.DiskBit(true);
            Assert.That(Requests(set), Is.EqualTo(SyncFound));
            Assert.That(set.Get(AmigaRegister.DSKBYTR) & 0x1000, Is.EqualTo(0x1000), "WORDEQUAL");
            set.Set(AmigaRegister.INTREQ, SyncFound);
            Turn(set, 0, 1);
            Assert.That(set.Get(AmigaRegister.DSKBYTR) & 0x1000, Is.Zero);
            Assert.That(Requests(set), Is.Zero);
            Words(set, Sync);
            Assert.That(Requests(set), Is.EqualTo(SyncFound));
        }

        [Test]
        public void SyncRegister_AsksAtOnce_WhenItsNewValueIsAlreadyThere()
        {
            ChipSet set = Create();
            Words(set, 0x1234);
            Assert.That(Requests(set), Is.Zero);
            set.Set(AmigaRegister.DSKSYNC, 0x1234);
            Assert.That(Requests(set), Is.EqualTo(SyncFound));
        }

        [Test]
        public void ByteRegister_HasEachByteOnce_WithoutDma()
        {
            ChipSet set = Create();
            Turn(set, 0x4E >> 1, 7);
            Assert.That(set.Get(AmigaRegister.DSKBYTR), Is.Zero);
            Turn(set, 0, 1);
            Assert.That(set.Bus.PeekByte(ChipSet.Window + AmigaRegister.DSKBYTR), Is.EqualTo(0x80), "a peek does not take the byte");
            Assert.That(set.Get(AmigaRegister.DSKBYTR), Is.EqualTo(0x804E));
            Assert.That(set.Get(AmigaRegister.DSKBYTR), Is.EqualTo(0x004E));
            Turn(set, 0x91, 8);
            Assert.That(set.Get(AmigaRegister.DSKBYTR), Is.EqualTo(0x8091));
        }

        [Test]
        public void ByteRegister_LinesUpOnATopBit_WhenAskedTo()
        {
            ChipSet set = Create(MsbSync);
            Turn(set, 0b000, 3);
            Turn(set, 0xD5, 8);
            Assert.That(set.Get(AmigaRegister.DSKBYTR), Is.EqualTo(0x80D5));
            Turn(set, 0b00, 2);
            Turn(set, 0xAA, 8);
            Assert.That(set.Get(AmigaRegister.DSKBYTR), Is.EqualTo(0x80AA));
        }

        [Test]
        public void FourMicrosecondBits_AreTwoCells()
        {
            ChipSet set = Create();
            set.Set(AmigaRegister.ADKCON, 0x0100);
            Turn(set, 0b10_00_10_10_00_00_10_00, 16);
            Assert.That(set.Get(AmigaRegister.DSKBYTR), Is.EqualTo(0x80B2));
            // A one in the second cell moves the next bit one cell on.
            Turn(set, 0b01_0_01_0_00_10_00_00_10_10, 18);
            Assert.That(set.Get(AmigaRegister.DSKBYTR), Is.EqualTo(0x80D3));
        }

        [TestCase(0x0010)]
        [TestCase(0x0200)]
        public void Read_StoresNothing_WhileADmaBitIsOff(int bit)
        {
            ChipSet set = Create();
            StartTransfer(set, 0x8010);
            set.Set(AmigaRegister.DMACON, bit);
            Words(set, 0x1111, 0x2222);
            set.Clock(227);
            Assert.That(set.Get(AmigaRegister.DSKBYTR) & 0x4000, Is.Zero);
            set.Set(AmigaRegister.DMACON, DiskOn);
            Words(set, 0x3333);
            set.Clock(227);
            Assert.That(Memory(set, 2), Is.EqualTo(new[] { 0x3333, 0 }));
        }

        [Test]
        public void DmaControlFromTheCopper_ReachesAgnusAndPaula()
        {
            ChipSet set = new ChipSet();
            StartTransfer(set, 0x8010);
            set.Poke(0x1000, AmigaRegister.DMACON, 0x8010, 0xFFFF, 0xFFFE);
            set.SetPointer(AmigaRegister.COP1LCH, 0x1000);
            set.Set(AmigaRegister.DMACON, 0x8280);
            Assert.That(set.Get(AmigaRegister.DSKBYTR) & 0x4000, Is.Zero);
            set.RunTo(0, 0x40);
            Assert.That(set.Get(AmigaRegister.DMACONR) & 0x3FF, Is.EqualTo(0x290));
            Assert.That(set.Get(AmigaRegister.DSKBYTR) & 0x4000, Is.EqualTo(0x4000));
        }

        [Test]
        public void LengthWithBit15Off_StopsWithoutAnInterrupt()
        {
            ChipSet set = Create();
            StartTransfer(set, 0x8010);
            Words(set, 0x1111);
            set.Clock(227);
            set.Set(AmigaRegister.DSKLEN, 0x4000);
            Words(set, 0x2222, 0x3333);
            set.Clock(227);
            Assert.That(Memory(set, 2), Is.EqualTo(new[] { 0x1111, 0 }));
            Assert.That(Requests(set), Is.Zero);
        }

        [Test]
        public void LengthOfZero_IsOverAtOnce()
        {
            ChipSet set = Create();
            StartTransfer(set, 0x8000);
            Assert.That(Requests(set), Is.EqualTo(BlockDone));
        }

        [Test]
        public void ReadWithoutADrive_Ends()
        {
            ChipSet set = Create();
            set.Poke(Buffer, 0xFFFF, 0xFFFF, 0xFFFF);
            StartTransfer(set, 0x8003);
            set.Clock(6 + (3 * 16 * 7));
            Assert.That(Requests(set), Is.Zero);
            set.Clock(1 + (3 * 227));
            Assert.That(Requests(set), Is.EqualTo(BlockDone));
            Assert.That(set.Peek(Buffer), Is.Zero);
        }

        [Test]
        public void ReadWithWordSync_WithoutADrive_GoesOnWaiting()
        {
            ChipSet set = Create(WordSync);
            StartTransfer(set, 0x8003);
            set.Clock(100 * 227);
            Assert.That(Requests(set), Is.Zero);
            Assert.That(set.Get(AmigaRegister.DSKBYTR) & 0x4000, Is.EqualTo(0x4000));
        }

        private static string DiskSlotsOfOneLine(ChipSet set)
        {
            set.RunTo(set.Agnus.Beam.Line + 1, 2);
            List<string> taken = new List<string>();
            for (int count = 3; count < 0x20; count++)
            {
                set.Clock();
                if (set.Agnus.Beam.Horizontal > 9 && !set.Agnus.TryTakeSlot()) taken.Add(set.Agnus.Beam.Horizontal.ToString("X"));
            }
            return string.Join(' ', taken);
        }

        [Test]
        public void Read_TakesOnlyTheSlotsItNeeds_TheLastOnesOfTheThree()
        {
            ChipSet set = Create();
            set.RunTo(100, 0x20);
            StartTransfer(set, 0x8010);
            Assert.That(DiskSlotsOfOneLine(set), Is.EqualTo("F"), "one word of empty cells came in this line");
            StartTransfer(set, 0x8010);
            for (int i = 0; i < 48; i++) set.Paula.DiskBit(true);
            Assert.That(DiskSlotsOfOneLine(set), Is.EqualTo("B D F"));
            set.Set(AmigaRegister.DSKLEN, 0x4000);
            Assert.That(DiskSlotsOfOneLine(set), Is.Empty);
        }

        [Test]
        public void Write_FillsTheBufferInTheFirstSlots()
        {
            ChipSet set = Create();
            StartTransfer(set, 0xC010);
            Assert.That(DiskSlotsOfOneLine(set), Is.EqualTo("B D F"));
            // From the first word at count $B to the next request at count 4 are 220 clocks. The first word
            // left the buffer at once and the second after 112 clocks, so two places are free.
            Assert.That(DiskSlotsOfOneLine(set), Is.EqualTo("B D"));
        }

        [Test]
        public void Write_SendsTheWordsTopBitFirst_AndLosesTheLastThreeBits()
        {
            ChipSet set = Create();
            set.Poke(Buffer, 0x4489, 0x552A, 0xAAA5, 0xFFFF);
            StartTransfer(set, 0xC003);
            Assert.That(set.Get(AmigaRegister.DSKBYTR) & 0x6000, Is.EqualTo(0x6000));
            string first = Turn(set, 0, 1);
            Assert.That(first, Is.EqualTo("-"), "no word yet");
            while (first == "-") first = Turn(set, 0, 1);
            Assert.That(first + Turn(set, 0, 46), Is.EqualTo("0100010010001001" + "0101010100101010" + "1010101010100" + "--"));
            Assert.That(Requests(set), Is.Zero);
            Assert.That(Turn(set, 0, 1), Is.EqualTo("-"));
            Assert.That(Requests(set), Is.EqualTo(BlockDone));
        }

        [Test]
        public void Write_OfFourMicrosecondBits_TakesTwoCellsForEachBit()
        {
            // ADKCON bit 8 off (chapter 8, table 8-8). One pulse for a one, so its second cell is empty.
            ChipSet set = Create();
            set.Set(AmigaRegister.ADKCON, 0x0100);
            set.Poke(Buffer, 0x4489, 0xAAA5, 0xFFFF);
            StartTransfer(set, 0xC002);
            string written = Turn(set, 0, 100).TrimStart('-');
            Assert.That(written[..64], Is.EqualTo(TwoCells("0100010010001001" + "1010101010100") + "------"));
            Assert.That(Requests(set), Is.EqualTo(BlockDone));
        }

        [Test]
        public void WrittenFourMicrosecondBits_AreReadBackAsTheSameWords()
        {
            ChipSet set = Create();
            set.Set(AmigaRegister.ADKCON, 0x0100);
            set.Poke(Buffer, 0x1234, 0xFFFF, 0x9ABC, 0xFFFF);
            StartTransfer(set, 0xC004);
            string track = Turn(set, 0, 200).Trim('-');

            ChipSet reader = Create();
            reader.Set(AmigaRegister.ADKCON, 0x0100);
            StartTransfer(reader, 0x8010);
            for (int i = 0; i < 96; i++) Turn(reader, track[i] - '0', 1);
            reader.Clock(227);
            Assert.That(Memory(reader, 3), Is.EqualTo(new[] { 0x1234, 0xFFFF, 0x9ABC }));
        }

        [Test]
        public void ReadWithoutWordSync_TakesTheNextBitAsTheFirstOfAWord()
        {
            // Measured on an Amiga 500 (not in the Commodore manuals).
            ChipSet set = Create();
            Turn(set, 0b10110, 5);
            StartTransfer(set, 0x8010);
            Words(set, 0x1234, 0x5678);
            set.Clock(227);
            Assert.That(Memory(set, 3), Is.EqualTo(new[] { 0x1234, 0x5678, 0 }));
        }

        private static string TwoCells(string bits)
        {
            StringBuilder cells = new StringBuilder();
            for (int i = 0; i < bits.Length; i++) cells.Append(bits[i]).Append('0');
            return cells.ToString();
        }

        // A line is 227 / 7 = 32.4 cells, a little more than two words, and the slots come once in a line.
        // Every start count is tried, so that a word can end at any place around the slots.
        [Test]
        public void Write_OfManyWords_HasNoCellBetweenThem()
        {
            const int Length = 200;
            StringBuilder expected = new StringBuilder();
            for (int i = 0; i < Length; i++) expected.Append(System.Convert.ToString(0x8001 | (i << 1), 2));
            expected.Length -= 3;
            for (int start = 0; start < 227; start++)
            {
                ChipSet set = Create();
                for (int i = 0; i < Length; i++) set.Poke(Buffer + (uint)(i * 2), 0x8001 | (i << 1));
                set.Poke(Buffer + (Length * 2), 0xFFFF, 0xFFFF);
                set.Clock(start);
                StartTransfer(set, 0xC000 | Length);
                string written = Turn(set, 0, (Length * 16) + 40).Trim('-');
                Assert.That(written, Is.EqualTo(expected.ToString()), "start " + start);
                Assert.That(Requests(set), Is.EqualTo(BlockDone));
            }
        }

        [Test]
        public void Write_NeedsTheWriteBitTwice()
        {
            ChipSet set = Create();
            set.Set(AmigaRegister.DSKLEN, 0x8010);
            set.Set(AmigaRegister.DSKLEN, 0xC010);
            set.Clock(2 * 227);
            Assert.That(set.Paula.DiskWriteBit(out _), Is.False);
            set.Set(AmigaRegister.DSKLEN, 0xC010);
            set.Clock(2 * 227);
            Assert.That(set.Paula.DiskWriteBit(out _), Is.True);
        }

        [Test]
        public void WriteWithWordSync_BeginsAfterTheMatch()
        {
            ChipSet set = Create(WordSync);
            set.Poke(Buffer, 0xF00F, 0x1234, 0x5678);
            StartTransfer(set, 0xC003);
            Assert.That(Turn(set, 0xAAAA, 16) + Turn(set, 0b01, 2) + Turn(set, Sync, 16), Is.EqualTo(new string('-', 34)));
            Assert.That(Turn(set, 0, 16), Is.EqualTo("1111000000001111"));
            Assert.That(Requests(set), Is.EqualTo(SyncFound), "the match asks for its interrupt (Hardware Reference Manual, page 250)");
        }
    }
}
