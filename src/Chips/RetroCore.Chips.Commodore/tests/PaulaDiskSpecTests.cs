//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Path: Chips/RetroCore.Chips.Commodore/tests/PaulaDiskSpecTests.cs

using System;
using System.Text;
using NUnit.Framework;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Tests
{
    /// <summary>
    /// The disk rules of Paula, one test for each. HRM is the Amiga Hardware Reference Manual, 3rd edition,
    /// pages 246-250 and 278-279; ASPG is the Amiga System Programmer's Guide, pages 200-202; IPFC is
    /// "Inside Paula's Floppy Controller, Part I", chapters 4 to 6; Keller is US patent 4,780,844.
    /// </summary>
    [TestFixture]
    public class PaulaDiskSpecTests
    {
        private const int DiskOn = 0x8210;
        private const int Fast = 0x0100;
        private const int MsbSync = 0x0200;
        private const int WordSync = 0x0400;
        private const int BlockDone = 1 << 1;
        private const int SyncFound = 1 << 12;
        private const int DmaIsOn = 0x4000;
        private const int WordEqual = 0x1000;
        private const int Sync = 0x4489;
        private const uint Buffer = 0x2000;
        private const int Line = 227;

        private static ChipSet Create(int diskControl)
        {
            ChipSet set = new ChipSet();
            set.Set(AmigaRegister.DMACON, DiskOn);
            set.Set(AmigaRegister.ADKCON, 0x8000 | diskControl);
            set.Set(AmigaRegister.DSKSYNC, Sync);
            set.SetPointer(AmigaRegister.DSKPTH, Buffer);
            set.Set(AmigaRegister.INTREQ, 0x7FFF);
            return set;
        }

        private static void Start(ChipSet set, int length)
        {
            set.Set(AmigaRegister.DSKLEN, 0x4000);
            set.Set(AmigaRegister.DSKLEN, 0x8000 | length);
            set.Set(AmigaRegister.DSKLEN, 0x8000 | length);
        }

        private static int Requests(ChipSet set) => set.Get(AmigaRegister.INTREQR) & (BlockDone | SyncFound);

        private static int Status(ChipSet set) => set.Get(AmigaRegister.DSKBYTR);

        private static int WordsLeft(ChipSet set) => set.Paula.PeekIndirectRegister16(0, AmigaRegister.DSKLEN) & 0x3FFF;

        // The drive gives one cell for each character, 7 colour clocks apart.
        private static void Cells(ChipSet set, string cells, int clocks = 7)
        {
            for (int i = 0; i < cells.Length; i++)
            {
                set.Paula.DiskBit(cells[i] == '1');
                set.Clock(clocks);
            }
        }

        private static string Bits(int value, int count) => Convert.ToString(value, 2).PadLeft(count, '0');

        private static void Word(ChipSet set, int word, int clocks = 7) => Cells(set, Bits(word, 16), clocks);

        // The cells Paula writes, '-' where the write gate is shut.
        private static string Written(ChipSet set, int cells)
        {
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < cells; i++)
            {
                if (set.Paula.DiskWriteBit(out bool one)) text.Append(one ? '1' : '0');
                else
                {
                    text.Append('-');
                    set.Paula.DiskBit(false);
                }
                set.Clock(7);
            }
            return text.ToString();
        }

        private static string Slow(string bits)
        {
            StringBuilder cells = new StringBuilder();
            for (int i = 0; i < bits.Length; i++) cells.Append(bits[i]).Append('0');
            return cells.ToString();
        }

        /// <summary>
        /// HRM page 249: FAST selects 2 microseconds for a bit, and off it is 4.
        /// </summary>
        [TestCase(Fast)]
        [TestCase(0)]
        public void Read_StoresTheSameWords_AtBothBitSpeeds(int speed)
        {
            ChipSet set = Create(speed);
            Start(set, 0x100);
            int[] words = { 0x1234, 0xA5C3, 0x8001 };
            for (int i = 0; i < words.Length; i++) Cells(set, speed != 0 ? Bits(words[i], 16) : Slow(Bits(words[i], 16)));
            Assert.That(WordsLeft(set), Is.EqualTo(0x100 - 3));
            set.Clock(Line);
            for (int i = 0; i < words.Length; i++) Assert.That(set.Peek(Buffer + (uint)(i * 2)), Is.EqualTo(words[i]), "word " + i);
        }

        /// <summary>
        /// Keller: every cell gives a bit, also those with no pulse, and the pulses are moved to the middle of the
        /// time in which a bit is looked for. Drift of one cell must not lose or add a bit.
        /// </summary>
        [Test]
        public void SlowBits_FollowPulsesThatComeACellLate()
        {
            ChipSet set = Create(0);
            // 1 0 1 1, each pulse one cell later than the time before it ended, then 0 1 0 0 at the normal place.
            Cells(set, "010" + "00" + "010" + "010" + "00" + "10" + "00" + "00");
            Assert.That(Status(set) & 0x80FF, Is.EqualTo(0x80B4));
        }

        /// <summary>
        /// Two pulses in one bit of 4 microseconds are one bit, and the time goes on.
        /// </summary>
        [Test]
        public void SlowBits_GoOnWhenEveryCellHasAPulse()
        {
            ChipSet set = Create(0);
            Cells(set, new string('1', 16));
            Assert.That(Status(set) & 0x80FF, Is.EqualTo(0x80FF));
        }

        /// <summary>
        /// HRM page 247: DMAEN "must be turned on twice". $4000 or $0000 in between means twice again.
        /// </summary>
        [TestCase(0x4000)]
        [TestCase(0x0000)]
        public void Start_NeedsTwoWritesInARow(int stop)
        {
            ChipSet set = Create(Fast);
            set.Set(AmigaRegister.DSKLEN, 0x8100);
            set.Set(AmigaRegister.DSKLEN, stop);
            set.Set(AmigaRegister.DSKLEN, 0x8100);
            Word(set, 0x1111);
            set.Clock(Line);
            Assert.That(set.Peek(Buffer), Is.Zero);
            Assert.That(WordsLeft(set), Is.EqualTo(0x100));
            set.Set(AmigaRegister.DSKLEN, 0x8100);
            Word(set, 0x2222);
            set.Clock(Line);
            Assert.That(set.Peek(Buffer), Is.EqualTo(0x2222));
        }

        /// <summary>
        /// IPFC 6.1: a write of DSKLEN starts when DMAEN was on before it. That is why step 5 of HRM page 247 puts
        /// $4000 there after each transfer.
        /// </summary>
        [Test]
        public void Start_NeedsOneWrite_WhenDmaenWasLeftOn()
        {
            ChipSet set = Create(Fast);
            Start(set, 1);
            Word(set, 0x1111);
            Assert.That(Requests(set), Is.EqualTo(BlockDone));
            set.Set(AmigaRegister.DSKLEN, 0x8100);
            Word(set, 0x2222);
            set.Clock(Line);
            Assert.That(set.Peek(Buffer), Is.EqualTo(0x2222));
        }

        /// <summary>
        /// A disk must not be written when the two writes of DSKLEN are not the same.
        /// </summary>
        [TestCase(0x8010, 0xC010)]
        [TestCase(0xC010, 0x8010)]
        public void Start_WithTwoDirections_MovesNothing(int first, int second)
        {
            ChipSet set = Create(Fast);
            set.Poke(Buffer, 0xFFFF, 0xFFFF);
            set.Set(AmigaRegister.DSKLEN, first);
            set.Set(AmigaRegister.DSKLEN, second);
            set.Clock(Line);
            Assert.That(Written(set, 64), Is.EqualTo(new string('-', 64)));
            Assert.That(set.Peek(Buffer), Is.EqualTo(0xFFFF));
            Assert.That(WordsLeft(set), Is.EqualTo(0x10));
        }

        /// <summary>
        /// HRM page 250: with WORDSYNC "DMA will start with the following word", at any place in the stream, at both
        /// bit speeds.
        /// </summary>
        [Test]
        public void WordSync_StartsWithTheWordAfterTheMatch([Range(0, 15)] int place, [Values(Fast, 0)] int speed)
        {
            ChipSet set = Create(WordSync | speed);
            Start(set, 0x100);
            string stream = Bits(0x5555, 16) + new string('0', place) + Bits(Sync, 16) + Bits(0x2AA9, 16) + Bits(0x5555, 16);
            Cells(set, speed != 0 ? stream : Slow(stream));
            Assert.That(WordsLeft(set), Is.EqualTo(0x100 - 2));
            set.Clock(Line);
            Assert.That(set.Peek(Buffer), Is.EqualTo(0x2AA9));
            Assert.That(set.Peek(Buffer + 2), Is.EqualTo(0x5555));
            Assert.That(Requests(set), Is.EqualTo(SyncFound));
        }

        /// <summary>
        /// The wait ends when WORDSYNC is turned off.
        /// </summary>
        [Test]
        public void WordSync_TurnedOff_EndsTheWait()
        {
            ChipSet set = Create(WordSync | Fast);
            Start(set, 0x100);
            Cells(set, "10101");
            set.Set(AmigaRegister.ADKCON, WordSync);
            Word(set, 0x1234);
            set.Clock(Line);
            Assert.That(set.Peek(Buffer), Is.EqualTo(0x1234));
        }

        /// <summary>
        /// HRM page 248 and ASPG page 202: WORDEQUAL is there for the 2 or 4 microseconds of one bit.
        /// </summary>
        [TestCase(Fast, 1)]
        [TestCase(0, 2)]
        public void WordEqual_LastsOneBit(int speed, int cellsInBit)
        {
            ChipSet set = Create(speed);
            string stream = speed != 0 ? Bits(Sync, 16) : Slow(Bits(Sync, 16));
            Cells(set, stream[..^1]);
            Assert.That(Status(set) & WordEqual, Is.Zero);
            Cells(set, stream[^1..]);
            for (int i = 0; i < cellsInBit; i++)
            {
                Assert.That(Status(set) & WordEqual, Is.EqualTo(WordEqual), "cell " + i);
                Cells(set, "0");
            }
            Assert.That(Status(set) & WordEqual, Is.Zero);
        }

        /// <summary>
        /// ASPG page 202: the interrupt comes when WORDEQUAL goes to 1, so a stream that stays equal asks once.
        /// </summary>
        [Test]
        public void SyncInterrupt_ComesWhenTheMatchBegins()
        {
            ChipSet set = Create(Fast);
            set.Set(AmigaRegister.DSKSYNC, 0xFFFF);
            Word(set, 0xFFFF);
            Assert.That(Requests(set), Is.EqualTo(SyncFound));
            set.Set(AmigaRegister.INTREQ, SyncFound);
            Cells(set, "111");
            Assert.That(Requests(set), Is.Zero);
            Assert.That(Status(set) & WordEqual, Is.EqualTo(WordEqual));
        }

        /// <summary>
        /// A reset chip has zero in both registers, and that is no sync word from a disk.
        /// </summary>
        [Test]
        public void Reset_AsksForNothing_AndEndsATransfer()
        {
            ChipSet set = Create(Fast);
            Start(set, 0xFFF);
            Word(set, 0x1111);
            set.Paula.Reset();
            Assert.That(Status(set) & 0xE0FF, Is.Zero);
            set.Clock(10 * Line);
            Assert.That(Requests(set), Is.Zero);
            Assert.That(WordsLeft(set), Is.Zero);
        }

        /// <summary>
        /// HRM pages 249 and 250: MSBSYNC looks for a one in the top bit of every disk byte, also at the slow speed
        /// of GCR.
        /// </summary>
        [TestCase(Fast)]
        [TestCase(0)]
        public void MsbSync_LinesUpEveryByte(int speed)
        {
            ChipSet set = Create(MsbSync | speed);
            int[] bytes = { 0xD5, 0xAA, 0x96, 0xFF, 0x80 };
            for (int i = 0; i < bytes.Length; i++)
            {
                string stream = new string('0', i) + Bits(bytes[i], 8);
                Cells(set, speed != 0 ? stream : Slow(stream));
                Assert.That(Status(set) & 0x80FF, Is.EqualTo(0x8000 | bytes[i]));
            }
        }

        /// <summary>
        /// HRM page 248: DMAON needs DSKEN and DMAEN of DMACON as well, and DISKWRITE shows the WRITE bit.
        /// </summary>
        [Test]
        public void Status_ShowsDmaAndDirection()
        {
            ChipSet set = Create(Fast);
            Start(set, 0x100);
            Assert.That(Status(set) & 0x6000, Is.EqualTo(DmaIsOn));
            set.Set(AmigaRegister.DMACON, 0x0010);
            Assert.That(Status(set) & 0x6000, Is.Zero);
            set.Set(AmigaRegister.DMACON, 0x8010);
            set.Set(AmigaRegister.DMACON, 0x0200);
            Assert.That(Status(set) & 0x6000, Is.Zero);
            set.Set(AmigaRegister.DMACON, 0x8200);
            Assert.That(Status(set) & 0x6000, Is.EqualTo(DmaIsOn));
            set.Set(AmigaRegister.DSKLEN, 0x4000);
            Assert.That(Status(set) & 0x6000, Is.EqualTo(0x2000));
        }

        /// <summary>
        /// IPFC 6.3: with an empty buffer the transfer is over before the last word gets there. With a word that
        /// still waits, the last one goes out as well, and the interrupt comes after it.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void LastWord_DependsOnTheBuffer(bool oneWaits)
        {
            ChipSet set = Create(Fast);
            set.RunTo(100, 0x20);
            Start(set, 2);
            Word(set, 0x1111, 0);
            if (!oneWaits) set.Clock(Line);
            Word(set, 0x2222, 0);
            Assert.That(Requests(set), Is.EqualTo(oneWaits ? 0 : BlockDone));
            set.Clock(Line);
            Assert.That(Requests(set), Is.EqualTo(BlockDone));
            Assert.That(set.Peek(Buffer), Is.EqualTo(0x1111));
            Assert.That(set.Peek(Buffer + 2), Is.EqualTo(oneWaits ? 0x2222 : 0));
            Assert.That(set.Peek(Buffer + 4), Is.Zero);
        }

        /// <summary>
        /// IPFC 4.11 and 4.12: three places, and nothing tells of a word too many. It is counted all the same.
        /// </summary>
        [Test]
        public void FullBuffer_LosesTheNewWord()
        {
            ChipSet set = Create(Fast);
            set.RunTo(100, 0x20);
            Start(set, 0x100);
            for (int i = 1; i <= 5; i++) Word(set, 0x1111 * i, 0);
            Assert.That(WordsLeft(set), Is.EqualTo(0x100 - 5));
            set.Clock(Line);
            Word(set, 0x6666, 0);
            set.Clock(Line);
            int[] expected = { 0x1111, 0x2222, 0x3333 };
            for (int i = 0; i < 3; i++) Assert.That(set.Peek(Buffer + (uint)(i * 2)), Is.EqualTo(expected[i]));
            Assert.That(Status(set) & 0x8000, Is.EqualTo(0x8000), "no fault is shown");
        }

        /// <summary>
        /// A read that is stopped while words wait leaves them in the chip, and they do not come out of the next one.
        /// </summary>
        [Test]
        public void StoppedRead_LeavesNothingForTheNextOne()
        {
            ChipSet set = Create(Fast);
            set.RunTo(100, 0x20);
            Start(set, 0x100);
            Word(set, 0x1111, 0);
            Word(set, 0x2222, 0);
            set.Set(AmigaRegister.DSKLEN, 0x4000);
            set.Clock(2 * Line);
            Assert.That(set.Peek(Buffer), Is.Zero);
            Assert.That(Requests(set), Is.Zero);
            set.RunTo(110, 0x20);
            set.Set(AmigaRegister.DSKLEN, 0x8100);
            set.Set(AmigaRegister.DSKLEN, 0x8100);
            Word(set, 0x3333, 0);
            set.Clock(Line);
            Assert.That(set.Peek(Buffer), Is.EqualTo(0x3333));
        }

        /// <summary>
        /// A new length for a running read counts from there.
        /// </summary>
        [Test]
        public void RunningRead_TakesANewLength()
        {
            ChipSet set = Create(Fast);
            Start(set, 0x100);
            Word(set, 0x1111);
            set.Set(AmigaRegister.DSKLEN, 0x8002);
            Word(set, 0x2222);
            Assert.That(WordsLeft(set), Is.EqualTo(1));
            Assert.That(Requests(set), Is.Zero);
            Word(set, 0x3333);
            set.Clock(Line);
            Assert.That(Requests(set), Is.EqualTo(BlockDone));
        }

        /// <summary>
        /// HRM page 247: on a write the last three bits are lost, at both speeds, and ASPG page 201: the interrupt
        /// comes when the last word is written.
        /// </summary>
        [TestCase(Fast)]
        [TestCase(0)]
        public void Write_LosesThreeBits_ThenAsksForTheInterrupt(int speed)
        {
            ChipSet set = Create(speed);
            set.Poke(Buffer, 0xA5C3, 0x1237, 0xFFFF);
            Start(set, 0x4002);
            string bits = Bits(0xA5C3, 16) + Bits(0x1237 >> 3, 13);
            string expected = speed != 0 ? bits : Slow(bits);
            string written = Written(set, 150);
            Assert.That(written.Trim('-'), Is.EqualTo(expected));
            Assert.That(Requests(set), Is.EqualTo(BlockDone));
            Assert.That(WordsLeft(set), Is.Zero);
            Assert.That(set.Peek(Buffer), Is.EqualTo(0xA5C3), "a write leaves memory as it is");
        }

        /// <summary>
        /// Keller: in write mode no data comes in from the drive, so no byte and no match.
        /// </summary>
        [Test]
        public void Write_TakesNothingIn()
        {
            ChipSet set = Create(Fast);
            set.Clock(Line);
            Status(set);
            Start(set, 0x4100);
            Word(set, Sync);
            Assert.That(Status(set) & 0x8000, Is.Zero);
            Assert.That(Requests(set), Is.Zero);
        }

        /// <summary>
        /// HRM page 247: with DMAEN off nothing is written, from the next cell on and without an interrupt.
        /// </summary>
        [Test]
        public void StoppedWrite_ShutsTheGateAtOnce()
        {
            ChipSet set = Create(Fast);
            set.Poke(Buffer, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF);
            Start(set, 0x4100);
            while (!set.Paula.DiskWriteBit(out _)) set.Clock(7);
            set.Set(AmigaRegister.DSKLEN, 0x4000);
            Assert.That(Written(set, 100), Is.EqualTo(new string('-', 100)));
            Assert.That(Requests(set), Is.Zero);
        }

        /// <summary>
        /// A write that memory does not feed shuts the gate when the words in the chip are out, goes on when the DMA
        /// is back, and loses no word.
        /// </summary>
        [Test]
        public void Write_WithDmaOff_WaitsForItsWords()
        {
            ChipSet set = Create(Fast);
            for (int i = 0; i < 8; i++) set.Poke(Buffer + (uint)(i * 2), 0x8001 + (i * 0x0110));
            Start(set, 0x4008);
            string first = Written(set, 40);
            set.Set(AmigaRegister.DMACON, 0x0010);
            first += Written(set, 200);
            Assert.That(first, Does.EndWith("-"));
            Assert.That(Requests(set), Is.Zero);
            set.Set(AmigaRegister.DMACON, DiskOn);
            string second = Written(set, 200);
            StringBuilder expected = new StringBuilder();
            for (int i = 0; i < 8; i++) expected.Append(Bits(0x8001 + (i * 0x0110), 16));
            expected.Length -= 3;
            Assert.That((first + second).Replace("-", string.Empty), Is.EqualTo(expected.ToString()));
            Assert.That(Requests(set), Is.EqualTo(BlockDone));
        }

        /// <summary>
        /// HRM page 250: with WORDSYNC "no data is transferred until a word is found". A short write has all its
        /// words in the chip by then and must still wait, and write them all.
        /// </summary>
        [Test]
        public void WriteWithWordSync_OfFewWords_WaitsAndEnds()
        {
            ChipSet set = Create(WordSync | Fast);
            set.Poke(Buffer, 0xF00F, 0x1238);
            Start(set, 0x4002);
            Word(set, 0x5555);
            set.Clock(2 * Line);
            Assert.That(Requests(set), Is.Zero);
            Word(set, Sync);
            Assert.That(Written(set, 32), Is.EqualTo(Bits(0xF00F, 16) + Bits(0x1238 >> 3, 13) + "---"));
            Assert.That(Requests(set), Is.EqualTo(BlockDone | 0x1000), "the match asks for an interrupt too (HRM page 250)");
        }

        /// <summary>
        /// HRM page 279: DSKDAT is the buffer the DMA fills, so a word put there by the processor is written too.
        /// </summary>
        [Test]
        public void DataRegister_IsTheWriteBuffer()
        {
            ChipSet set = Create(Fast);
            set.Set(AmigaRegister.DMACON, 0x0010);
            Start(set, 0x4002);
            set.Set(AmigaRegister.DSKDAT, 0x8421);
            set.Set(AmigaRegister.DSKDAT, 0xFFFF);
            set.Set(AmigaRegister.DSKDAT, 0x1111);
            Assert.That(Written(set, 32), Is.EqualTo(Bits(0x8421, 16) + "1111111111111---"));
            Assert.That(Requests(set), Is.EqualTo(BlockDone));
        }

        /// <summary>
        /// Keller: the cells go on with no pulses. A write without a drive ends as well.
        /// </summary>
        [Test]
        public void Write_WithoutADrive_Ends()
        {
            ChipSet set = Create(Fast);
            Start(set, 0x4010);
            set.Clock(Line);
            Assert.That(Requests(set), Is.Zero);
            set.Clock((16 * 16 * 7) + Line);
            Assert.That(Requests(set), Is.EqualTo(BlockDone));
        }
    }
}
