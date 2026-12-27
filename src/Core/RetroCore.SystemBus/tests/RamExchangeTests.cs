//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Threading;
using NUnit.Framework;
using RetroCore.SystemBus.Memory;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// Pins <see cref="RAM.Exchange"/> and <see cref="RAM.TestAndSetLock"/>: the store that hands
    /// back the old byte in one step, and the one lock all memories share for a test-and-set.
    /// </summary>
    [TestFixture]
    public class RamExchangeTests
    {
        [Test]
        public void Exchange_ReturnsTheOldByte_AndStoresTheNewOne()
        {
            RAM ram = new RAM(0x1000, 0x100, "ram");
            ram.Write(0x1010, 0x12);

            Assert.That(ram.Exchange(0x1010, 0xFF), Is.EqualTo(0x12));
            Assert.That(ram.Read(0x1010), Is.EqualTo(0xFF));
            Assert.That(ram.Exchange(0x1010, 0x00), Is.EqualTo(0xFF));
            Assert.That(ram.Read(0x1010), Is.EqualTo(0x00));
        }

        [Test]
        public void Exchange_LeavesTheNeighbouringCellsAlone()
        {
            RAM ram = new RAM(0, 0x10, "ram");
            ram.Write(4, 0x44);
            ram.Write(6, 0x66);

            ram.Exchange(5, 0xFF);

            Assert.That(ram.Read(4), Is.EqualTo(0x44));
            Assert.That(ram.Read(5), Is.EqualTo(0xFF));
            Assert.That(ram.Read(6), Is.EqualTo(0x66));
        }

        [Test]
        public void TestAndSetLock_IsTheSameObjectForEveryMemory()
        {
            RAM a = new RAM(0, 0x10, "a");
            RAM b = new RAM(0x100, 0x10, "b");

            Assert.That(a.TestAndSetLock, Is.SameAs(b.TestAndSetLock));
            Assert.That(a.TestAndSetLock, Is.SameAs(RAM.AnyTestAndSetLock));
        }

        [Test]
        public void Exchange_FromTwoThreads_HandsTheFreeCellToExactlyOneOfThemEachRound()
        {
            // Two threads both try to take a free cell (0x00) by storing 0xFF. With a read and a
            // write as two steps both can see 0x00; with one exchange exactly one of them does.
            RAM ram = new RAM(0, 0x10, "ram");
            const int Rounds = 20000;
            int[] wins = new int[2];
            int bothWon = 0;
            using Barrier start = new Barrier(2);
            using Barrier end = new Barrier(2, _ =>
            {
                if (wins[0] + wins[1] != 1) bothWon++;
                wins[0] = 0;
                wins[1] = 0;
                ram.Write(3, 0x00);
            });

            void Run(int me)
            {
                for (int i = 0; i < Rounds; i++)
                {
                    start.SignalAndWait();
                    if (ram.Exchange(3, 0xFF) == 0x00) wins[me] = 1;
                    end.SignalAndWait();
                }
            }

            Thread t0 = new Thread(() => Run(0));
            Thread t1 = new Thread(() => Run(1));
            t0.Start();
            t1.Start();
            t0.Join();
            t1.Join();

            Assert.That(bothWon, Is.EqualTo(0), "rounds where not exactly one thread got the cell");
        }
    }
}
