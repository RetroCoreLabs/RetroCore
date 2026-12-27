//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Buses.NDBus.HDLC;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests.NDBusDevices
{
    /// <summary>
    /// The HDLC card's "is there an empty block after this one?" check, at the end of SINTRAN's
    /// receive ring.
    /// </summary>
    /// <remarks>
    /// SINTRAN's receive list is a ring: empty blocks (key ERB) and, last, a new-list-pointer entry
    /// (key NLP) that leads back to the start (SINTRAN-HDLC.TXT 104666: "IF LIINT.LKEY=NLP THEN
    /// LISTP=:LIINT"). The card itself follows NLP back to the start (LoadNextRXBuffer).
    ///
    /// The check that runs after every received frame (DMAReceiver.SetRXDMAFlag) did not follow NLP.
    /// So after a frame landed in the LAST block of the ring, the card reported "list empty" even
    /// though the first block was free again. SINTRAN's receive interrupt (HIINT, SINTRAN-HDLC.TXT
    /// 104473) then sets ACTSW=0, "DEVICE STOPPED", while the card keeps receiving. The next
    /// interrupt finds ACTSW=0 and is counted as a dummy interrupt ("EXPECTING NOTHING", 104442),
    /// so a frame that arrived right behind is never handed to XMSG.
    /// Found 2026-12-08 from RetroIO's report: D100 HDLC line 2 acknowledges the first of two
    /// back-to-back frames, never the second, and then stops answering.
    /// </remarks>
    public class TestNDHDLCReceiveListWrap
    {
        private const uint ListAddress = 0x1000;
        private const ushort EmptyReceiverBlock = 0b010 << 8;
        private const ushort FullReceiverBlock = 0b011 << 8;
        private const ushort NewListPointer = 0b110 << 8;

        [Test]
        public void LastBlockOfRing_NextIsFirstBlock_WhenFirstIsEmpty()
        {
            var memory = new Dictionary<uint, int>();
            // Ring: block 0 empty, block 1 empty (the one being filled), then NLP back to block 0.
            WriteEntry(memory, 0, EmptyReceiverBlock);
            WriteEntry(memory, 1, EmptyReceiverBlock);
            WriteEntry(memory, 2, NewListPointer);

            DMAControlBlocks blocks = MakeBlocks(memory);
            blocks.SetRXPointer(ListAddress, 1);

            Assert.That(blocks.IsNextRXbufValid(), Is.True,
                "after the last block the ring goes back to block 0, which is empty");
        }

        [Test]
        public void LastBlockOfRing_NoNextBlock_WhenFirstIsStillFull()
        {
            var memory = new Dictionary<uint, int>();
            WriteEntry(memory, 0, FullReceiverBlock);
            WriteEntry(memory, 1, EmptyReceiverBlock);
            WriteEntry(memory, 2, NewListPointer);

            DMAControlBlocks blocks = MakeBlocks(memory);
            blocks.SetRXPointer(ListAddress, 1);

            Assert.That(blocks.IsNextRXbufValid(), Is.False,
                "block 0 has not been emptied by SINTRAN yet, so the list really is empty");
        }

        [Test]
        public void MiddleOfRing_NextBlockEmpty()
        {
            var memory = new Dictionary<uint, int>();
            WriteEntry(memory, 0, EmptyReceiverBlock);
            WriteEntry(memory, 1, EmptyReceiverBlock);
            WriteEntry(memory, 2, NewListPointer);

            DMAControlBlocks blocks = MakeBlocks(memory);
            blocks.SetRXPointer(ListAddress, 0);

            Assert.That(blocks.IsNextRXbufValid(), Is.True);
        }

        private static DMAControlBlocks MakeBlocks(Dictionary<uint, int> memory)
        {
            var blocks = new DMAControlBlocks();
            blocks.OnReadDMA += (uint address, out int data) => data = memory.TryGetValue(address, out int v) ? v : 0;
            blocks.OnWriteDMA += (address, data) => memory[address] = data;
            return blocks;
        }

        // A list entry is 4 words: key, byte count, most and least significant memory address.
        // An NLP entry's address is the list start.
        private static void WriteEntry(Dictionary<uint, int> memory, int index, ushort key)
        {
            uint at = ListAddress + (uint)(index * 4);
            memory[at] = key;
            memory[at + 1] = 0;
            memory[at + 2] = 0;
            memory[at + 3] = key == NewListPointer ? (int)ListAddress : 0x2000 + index * 0x100;
        }
    }
}
