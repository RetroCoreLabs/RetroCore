//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>The store that holds the transfers of a bus: what it keeps, and that recording takes no memory.</summary>
    [TestFixture]
    public class BusTransferStoreTests
    {
        private sealed class Words : IBusTransferWords
        {
            public int Asked;

            public void TransferInWords(in BusTransferHead head, BusTransfer transfer)
            {
                Asked++;
                transfer.What = "transfer " + head.Id;
            }

            public string StepInWords(in BusTransferHead head, in BusTransferMark mark, ReadOnlySpan<byte> bytes) => "step " + mark.Code;
        }

        /// <summary>Only the newest transfers stay, and one that did not change is not put in words again.</summary>
        [Test]
        public void TheNewestStay_AndOnlyChangesAreReadAgain()
        {
            BusTransferStore store = new BusTransferStore();
            Words words = new Words();
            for (int i = 0; i < BusTransferStore.Capacity + 10; i++)
            {
                int id = store.Open(3, i, (ulong)i);
                store.Step(id, 1, 3, 0, i, (ulong)i);
                store.Close(id, 0, BusTransferState.Done, i, (ulong)i);
            }
            IReadOnlyList<BusTransfer> all = store.Read(words);
            Assert.That(all, Has.Count.EqualTo(BusTransferStore.Capacity));
            Assert.That(all[0].Id, Is.EqualTo(11));
            int asked = words.Asked;
            store.Step(all[5].Id, 2, 3, 0, 9999, 9999);
            BusTransfer kept = all[6];
            all = store.Read(words);
            Assert.That(words.Asked, Is.EqualTo(asked + 1));
            Assert.That(all[6], Is.SameAs(kept));
            Assert.That(all[5].Steps, Has.Count.EqualTo(2));
        }

        /// <summary>Data that was written over is gone, and the transfer says so rather than showing others' bytes.</summary>
        [Test]
        public void DataWrittenOver_IsForgotten()
        {
            BusTransferStore store = new BusTransferStore();
            Words words = new Words();
            int first = store.Open(3, 1, 1);
            store.Step(first, 1, 3, 0, 1, 1);
            store.Byte(first, 0xAB, true, false, 1, 1);
            Assert.That(store.Read(words)[0].DataFromDevice, Is.EqualTo(new byte[] { 0xAB }));
            int second = store.Open(3, 2, 2);
            store.Step(second, 1, 3, 0, 2, 2);
            for (int i = 0; i < BusTransferStore.ByteCapacity; i++) store.Byte(second, 1, true, false, 2, 2);

            Assert.That(store.Read(words)[0].DataFromDevice, Is.Null);
            Assert.That(store.Read(words)[0].BytesFromDevice, Is.EqualTo(1), "how many there were is still known");
            Assert.That(store.Read(words)[1].DataFromDevice, Has.Count.EqualTo(BusTransferStore.ByteCapacity));
        }

        /// <summary>Recording allocates nothing once the store is there.</summary>
        [Test]
        public void Recording_TakesNoMemory()
        {
            BusTransferStore store = new BusTransferStore();
            store.Open(3, 1, 1);
            Record(store);
            long before = GC.GetAllocatedBytesForCurrentThread();
            Record(store);
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
        }

        private static void Record(BusTransferStore store)
        {
            for (int i = 0; i < 10000; i++)
            {
                int id = store.Open(3, i, (ulong)i);
                for (int s = 0; s < 30; s++)
                {
                    store.Step(id, s, 3, 0, i, (ulong)i);
                    store.Byte(id, (byte)s, (s & 1) == 0, false, i, (ulong)i);
                }
                store.Close(id, 0, BusTransferState.Done, i, (ulong)i);
            }
        }
    }
}
