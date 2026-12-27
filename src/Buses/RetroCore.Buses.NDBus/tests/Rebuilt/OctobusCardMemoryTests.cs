//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Buses.NDBus;
using RetroCore.Buses.NDBus.SharedMemory;

namespace RetroCore.Buses.NDBus.Tests.Rebuilt
{
    /// <summary>
    /// What it costs to make an Octobus card. The card carries an 8 MB memory of its own (the
    /// MPM-5). It also hands out a second, 2 x 128 MB shared memory object through one property;
    /// that object is made the first time somebody asks for it, not for every card.
    /// </summary>
    [TestFixture]
    public class OctobusCardMemoryTests
    {
        /// <summary>The card's own 8 MB plus room for its queues and tables.</summary>
        private const long MostBytesForANewCard = 32L * 1024 * 1024;

        [Test]
        public void ANewCard_TakesItsOwnEightMegabytes_NotTheBigSharedMemory()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            var card = new NDBusOctobus(thumbwheel: 0);
            long taken = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(taken, Is.GreaterThanOrEqualTo(8L * 1024 * 1024), "the MPM-5 memory is made with the card");
            Assert.That(taken, Is.LessThan(MostBytesForANewCard));
            GC.KeepAlive(card);
        }

        [Test]
        public void TheSharedMemoryProperty_StillGivesTheFullSizeObject_AndTheSameOneEachTime()
        {
            var card = new NDBusOctobus(thumbwheel: 0);

            long before = GC.GetAllocatedBytesForCurrentThread();
            NDSharedMemory first = card.SharedMemory;
            long taken = GC.GetAllocatedBytesForCurrentThread() - before;
            NDSharedMemory second = card.SharedMemory;

            Assert.That(first, Is.Not.Null);
            Assert.That(second, Is.SameAs(first));
            Assert.That(taken, Is.GreaterThanOrEqualTo((long)NDSharedMemory.SHARED_SEG_SIZE + NDSharedMemory.NO_CACHE_SEG_SIZE),
                "both 128 MB parts are there, as before");
        }
    }
}
