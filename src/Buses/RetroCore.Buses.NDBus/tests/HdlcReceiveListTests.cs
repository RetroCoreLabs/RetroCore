//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus.HDLC;

namespace RetroCore.Buses.NDBus.Tests
{
    /// <summary>
    /// How the HDLC DMA card walks its receive list (ND-12.018.01, section II.3.3.1.1 and page A-42):
    /// after a used block the list pointer goes up by four words, a "new list pointer" entry is
    /// followed, and any other key than "empty receiver block" means that the list is empty.
    /// </summary>
    [TestFixture]
    public class HdlcReceiveListTests
    {
        private const uint List = 0x0100;       // four words for each entry
        private const uint OtherList = 0x3000;
        private const uint Buffers = 0x4000;    // sixteen words for each block

        private ushort[] _memory = null!;
        private DMAControlBlocks _blocks = null!;

        [SetUp]
        public void SetUp()
        {
            _memory = new ushort[0x10000];
            _blocks = new DMAControlBlocks();
            _blocks.OnReadDMA += (uint address, out int data) => data = _memory[address & 0xFFFF];
            _blocks.OnWriteDMA += (address, data) => _memory[address & 0xFFFF] = data;
        }

        [Test]
        public void AListOf300Blocks_IsUsedToItsEnd()
        {
            for (int i = 0; i < 300; i++) Entry(List, i, KeyFlags.EmptyReceiverBlock, Block(i));
            _blocks.SetRXPointer(List, 0);

            for (int i = 0; i < 300; i++)
            {
                Assert.That(_blocks.RX_DCB.DataMemoryAddress, Is.EqualTo(Block(i)), "block " + i);
                bool more = UseTheBlock();
                Assert.That(more, Is.EqualTo(i < 299), "a free block after block " + i);
            }
        }

        [Test]
        public void AtAUsedEntry_ThePointerStays_UntilTheEntryIsFreeAgain()
        {
            Entry(List, 0, KeyFlags.EmptyReceiverBlock, Block(0));
            Entry(List, 1, KeyFlags.FullReceiverBlock, Block(1));
            Entry(List, 2, KeyFlags.EmptyReceiverBlock, Block(2));   // free, but not the next in turn
            _blocks.SetRXPointer(List, 0);

            Assert.That(UseTheBlock(), Is.False, "entry 1 is not free");
            Assert.That(_blocks.LoadNextRXBuffer(), Is.False, "asked again, it is still entry 1");

            Entry(List, 1, KeyFlags.EmptyReceiverBlock, Block(1));
            Assert.That(_blocks.LoadNextRXBuffer(), Is.True);
            Assert.That(_blocks.RX_DCB.DataMemoryAddress, Is.EqualTo(Block(1)));
        }

        [Test]
        public void AStartOnANewListPointer_FollowsIt()
        {
            Entry(List, 0, KeyFlags.NewListPointer, OtherList);
            Entry(OtherList, 0, KeyFlags.EmptyReceiverBlock, Block(7));
            _blocks.SetRXPointer(List, 0);

            Assert.That(_blocks.LoadNextRXBuffer(), Is.True);
            Assert.That(_blocks.RX_DCB.DataMemoryAddress, Is.EqualTo(Block(7)));
        }

        [Test]
        public void ARing_GoesRound_InOrder()
        {
            for (int i = 0; i < 3; i++) Entry(List, i, KeyFlags.EmptyReceiverBlock, Block(i));
            Entry(List, 3, KeyFlags.NewListPointer, List);
            _blocks.SetRXPointer(List, 0);

            for (int i = 0; i < 9; i++)
            {
                Assert.That(_blocks.RX_DCB.DataMemoryAddress, Is.EqualTo(Block(i % 3)), "frame " + i);
                UseTheBlock();
                Entry(List, i % 3, KeyFlags.EmptyReceiverBlock, Block(i % 3));   // the driver gives it back
            }
        }

        private static uint Block(int number) => Buffers + (uint)(number * 16);

        private void Entry(uint list, int number, KeyFlags key, uint address)
        {
            uint at = list + (uint)(number * 4);
            _memory[at] = (ushort)key;
            _memory[at + 1] = 0;
            _memory[at + 2] = (ushort)(address >> 16);
            _memory[at + 3] = (ushort)address;
        }

        // A whole frame of one byte into the block, then on to the next entry of the list.
        private bool UseTheBlock()
        {
            _blocks.WriteNextByteDMA(0x55, true);
            _blocks.MarkBufferReceived(0x03);
            return _blocks.LoadNextRXBuffer();
        }
    }
}
