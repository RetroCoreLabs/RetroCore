//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Path: Chips/RetroCore.Chips.Commodore/tests/PaulaDiskReadTests.cs

using NUnit.Framework;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Tests
{
    /// <summary>
    /// The way of a bit from the head to memory: shift register, counter, sync compare, buffer and length. Amiga
    /// Hardware Reference Manual, chapter 8 (DSKLEN, DSKBYTR, ADKCON, DSKSYNC).
    /// </summary>
    [TestFixture]
    public class PaulaDiskReadTests
    {
        private const int DiskOn = 0x8210;
        private const int WordSync = 0x8400;
        private const int MsbSync = 0x8200;
        private const int BlockDone = 1 << 1;
        private const int SyncFound = 1 << 12;
        private const int WordEqual = 0x1000;
        private const int Sync = 0x4489;
        private const uint Buffer = 0x2000;

        private static ChipSet Create(int diskControl = 0x8000)
        {
            ChipSet set = new ChipSet();
            set.Set(AmigaRegister.DMACON, DiskOn);
            set.Set(AmigaRegister.ADKCON, diskControl | 0x8100);
            set.Set(AmigaRegister.DSKSYNC, Sync);
            set.SetPointer(AmigaRegister.DSKPTH, Buffer);
            set.Set(AmigaRegister.INTREQ, 0x7FFF);
            return set;
        }

        private static void StartRead(ChipSet set, int length)
        {
            set.Set(AmigaRegister.DSKLEN, 0x4000);
            set.Set(AmigaRegister.DSKLEN, 0x8000 | length);
            set.Set(AmigaRegister.DSKLEN, 0x8000 | length);
        }

        private static void Bits(ChipSet set, int bits, int count, int clocks = 7)
        {
            for (int i = count - 1; i >= 0; i--)
            {
                set.Paula.DiskBit(((bits >> i) & 1) != 0);
                if (clocks != 0) set.Clock(clocks);
            }
        }

        private static int Requests(ChipSet set) => set.Get(AmigaRegister.INTREQR) & (BlockDone | SyncFound);

        private static int WordsLeft(ChipSet set) => set.Paula.PeekIndirectRegister16(0, AmigaRegister.DSKLEN) & 0x3FFF;

        /// <summary>
        /// "The last word in a disk-read DMA operation may not come in": with one word there is nothing before it
        /// in the buffer, so it never comes in.
        /// </summary>
        [Test]
        public void ReadOfOneWord_EndsWithItsLastBit_AndStoresNothing()
        {
            ChipSet set = Create();
            StartRead(set, 1);
            Bits(set, 0x1111, 15);
            Assert.That(Requests(set), Is.Zero);
            set.Paula.DiskBit(true);
            Assert.That(Requests(set), Is.EqualTo(BlockDone));
            set.Clock(2 * 227);
            Assert.That(set.Peek(Buffer), Is.Zero);
        }

        /// <summary>
        /// While a word waits for its slot the read is not over, and the last word is stored.
        /// </summary>
        [Test]
        public void LastWord_IsStored_WhenTheOneBeforeItStillWaits()
        {
            ChipSet set = Create();
            StartRead(set, 2);
            Bits(set, 0x1111, 16, 0);
            Bits(set, 0x2222, 16, 0);
            Bits(set, 0x3333, 16, 0);
            Assert.That(Requests(set), Is.Zero, "the words are still in the chip");
            set.Clock(2 * 227);
            Assert.That(Requests(set), Is.EqualTo(BlockDone));
            Assert.That(set.Peek(Buffer), Is.EqualTo(0x1111));
            Assert.That(set.Peek(Buffer + 2), Is.EqualTo(0x2222));
            Assert.That(set.Peek(Buffer + 4), Is.Zero, "a word after the length");
        }

        /// <summary>
        /// "As each data word is transferred, the length value is decremented."
        /// </summary>
        [Test]
        public void Length_CountsTheWords_ButNotWhileDmaIsOff()
        {
            ChipSet set = Create();
            StartRead(set, 0x100);
            Bits(set, 0x1111, 15);
            Assert.That(WordsLeft(set), Is.EqualTo(0x100));
            Bits(set, 1, 1);
            Assert.That(WordsLeft(set), Is.EqualTo(0xFF));
            set.Set(AmigaRegister.DMACON, 0x0010);
            Bits(set, 0x2222, 16);
            Assert.That(WordsLeft(set), Is.EqualTo(0xFF));
            set.Set(AmigaRegister.DMACON, DiskOn);
            Bits(set, 0x3333, 16);
            Assert.That(WordsLeft(set), Is.EqualTo(0xFE));
        }

        /// <summary>
        /// The words that go by while the read waits for the sync word are not counted, nor is the sync word when it
        /// ends together with a word.
        /// </summary>
        [Test]
        public void Length_DoesNotCountWordsBeforeTheMatch()
        {
            ChipSet set = Create(WordSync);
            StartRead(set, 0x100);
            Bits(set, 0x5555, 16);
            Bits(set, Sync, 16);
            Assert.That(WordsLeft(set), Is.EqualTo(0x100));
            Bits(set, 0x2AAA, 16);
            Assert.That(WordsLeft(set), Is.EqualTo(0xFF));
            set.Clock(227);
            Assert.That(set.Peek(Buffer), Is.EqualTo(0x2AAA));
        }

        /// <summary>
        /// WORDEQUAL "is true only while the input stream matches", and the interrupt comes "independent of the
        /// WORDSYNC enable", also in the middle of a word.
        /// </summary>
        [TestCase(0x8000)]
        [TestCase(WordSync)]
        public void WordEqual_IsTrueForOneBit_AtAnyPlaceInTheStream(int control)
        {
            ChipSet set = Create(control);
            StartRead(set, 0x100);
            for (int place = 0; place < 20; place++)
            {
                Bits(set, 0, 16 + place);
                Bits(set, Sync >> 1, 15);
                Assert.That(set.Get(AmigaRegister.DSKBYTR) & WordEqual, Is.Zero, "one bit before, place " + place);
                Bits(set, 1, 1);
                Assert.That(set.Get(AmigaRegister.DSKBYTR) & WordEqual, Is.EqualTo(WordEqual), "place " + place);
                Assert.That(Requests(set), Is.EqualTo(SyncFound));
                Bits(set, 0, 1);
                Assert.That(set.Get(AmigaRegister.DSKBYTR) & WordEqual, Is.Zero, "one bit after, place " + place);
                set.Set(AmigaRegister.INTREQ, SyncFound);
            }
        }

        /// <summary>
        /// The match lines up the bytes for the processor as well as the words.
        /// </summary>
        [TestCase(WordSync, 0x8055)]
        [TestCase(0x8000, 0x0000)]
        public void BytesAfterTheMatch_BeginWithIt_OnlyWithWordSync(int control, int expected)
        {
            ChipSet set = Create(control);
            Bits(set, 0b101, 3);
            Bits(set, Sync, 16);
            set.Get(AmigaRegister.DSKBYTR);
            Bits(set, 0x55 >> 1, 7);
            if (expected == 0) set.Get(AmigaRegister.DSKBYTR);
            else Assert.That(set.Get(AmigaRegister.DSKBYTR) & 0x8000, Is.Zero, "seven bits");
            Bits(set, 1, 1);
            int read = set.Get(AmigaRegister.DSKBYTR);
            Assert.That(expected == 0 ? read & 0x8000 : read, Is.EqualTo(expected));
        }

        /// <summary>
        /// DSKBYTR holds one byte: one that is not read is lost.
        /// </summary>
        [Test]
        public void ByteRegister_HasTheNewestByte()
        {
            ChipSet set = Create();
            Bits(set, 0x4E, 8);
            Bits(set, 0x92, 8);
            Assert.That(set.Get(AmigaRegister.DSKBYTR), Is.EqualTo(0x8092));
            Bits(set, 0x5, 4);
            Assert.That(set.Get(AmigaRegister.DSKBYTR), Is.EqualTo(0x0092), "half a byte does not show");
        }

        /// <summary>
        /// MSBSYNC looks for the one in the top bit "on every disk byte". A zero in the other bits is data.
        /// </summary>
        [Test]
        public void MsbSync_SkipsZerosBetweenTheBytes_AndNoneInThem()
        {
            ChipSet set = Create(MsbSync);
            int[] bytes = { 0x96, 0xFF, 0x80, 0xAA, 0xD5 };
            for (int i = 0; i < bytes.Length; i++)
            {
                Bits(set, 0, i);
                Bits(set, bytes[i], 8);
                Assert.That(set.Get(AmigaRegister.DSKBYTR), Is.EqualTo(0x8000 | bytes[i]), "byte " + i);
            }
            set.Set(AmigaRegister.ADKCON, MsbSync & 0x7FFF);
            Bits(set, 0x12, 8);
            Assert.That(set.Get(AmigaRegister.DSKBYTR), Is.EqualTo(0x8012), "MSBSYNC off");
        }

        /// <summary>
        /// With MSBSYNC a word in memory is two whole bytes, whatever lies between them on the disk.
        /// </summary>
        [Test]
        public void MsbSync_StoresWholeBytes()
        {
            ChipSet set = Create(MsbSync);
            Bits(set, 0xFF, 8);
            StartRead(set, 0x100);
            Bits(set, 0, 3);
            Bits(set, 0xD5, 8);
            Bits(set, 0, 2);
            Bits(set, 0xAA, 8);
            set.Clock(227);
            Assert.That(set.Peek(Buffer), Is.EqualTo(0xD5AA));
        }

        /// <summary>
        /// The buffer has three places, one for each slot of a line; the first word in is the first to go out.
        /// </summary>
        [Test]
        public void Buffer_HoldsThreeWords_InTheirOrder()
        {
            ChipSet set = Create();
            StartRead(set, 0x100);
            for (int word = 1; word <= 3; word++)
            {
                Bits(set, 0x1111 * word, 16, 0);
                Assert.That(set.Paula.DiskWordsWanted(out bool toMemory), Is.EqualTo(word));
                Assert.That(toMemory, Is.True);
            }
            for (int word = 1; word <= 3; word++) Assert.That(set.Paula.DiskWordToMemory(), Is.EqualTo(0x1111 * word));
        }

        /// <summary>
        /// The fourth word has no place: the first ones stay as they are.
        /// </summary>
        [Test]
        public void Buffer_KeepsItsFirstWords_WhenNoSlotCame()
        {
            ChipSet set = Create();
            StartRead(set, 0x100);
            for (int word = 1; word <= 4; word++) Bits(set, 0x1111 * word, 16, 0);
            Assert.That(set.Paula.DiskWordsWanted(out _), Is.EqualTo(3));
            Assert.That(set.Paula.DiskWordToMemory(), Is.EqualTo(0x1111));
            Assert.That(set.Paula.DiskWordToMemory(), Is.EqualTo(0x2222));
            Assert.That(set.Paula.DiskWordToMemory(), Is.EqualTo(0x3333));
        }

        /// <summary>
        /// After the block interrupt the disk goes on turning: bytes and matches still come, words do not.
        /// </summary>
        [Test]
        public void AfterTheRead_BytesAndMatchesStillCome()
        {
            ChipSet set = Create();
            StartRead(set, 1);
            Bits(set, 0x1111, 16);
            set.Set(AmigaRegister.INTREQ, 0x7FFF);
            Bits(set, Sync, 16);
            Assert.That(Requests(set), Is.EqualTo(SyncFound));
            Assert.That(set.Get(AmigaRegister.DSKBYTR), Is.EqualTo(0x8000 | 0x4000 | WordEqual | (Sync & 0xFF)),
                "DMAON stays until DSKLEN is cleared (Hardware Reference Manual, page 278)");
            set.Clock(227);
            Assert.That(set.Peek(Buffer), Is.Zero);
        }
    }
}
