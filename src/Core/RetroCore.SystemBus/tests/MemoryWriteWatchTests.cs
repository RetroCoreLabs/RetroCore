//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// <see cref="MemoryWriteWatch"/> (hears writes to one address, takes nothing) and
    /// <see cref="SystemBus.WriteVideoMemory"/> (a DMA write past overlays and the intercept).
    /// </summary>
    [TestFixture]
    public class MemoryWriteWatchTests
    {
        /// <summary>The watch is told of a write to its address only, and the write still lands in RAM.</summary>
        [Test]
        public void Watch_HearsWritesToItsAddressOnly_AndTheWriteStillLands()
        {
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0x0000, 0xFFFF, new byte[0x10000], false, "RAM");
            int seen = 0;
            byte last = 0;
            bus.SetMemoryIntercept(new MemoryWriteWatch(0xFF00, value => { seen++; last = value; }));

            bus.WriteMemory(0xFF00, 0x5A);
            bus.WriteMemory(0xFF01, 0x11);
            bus.WriteMemory(0x1234, 0x22);

            Assert.That(seen, Is.EqualTo(1));
            Assert.That(last, Is.EqualTo(0x5A));
            Assert.That(bus.ReadMemory(0xFF00), Is.EqualTo(0x5A), "the write was not taken");
            Assert.That(bus.ReadMemory(0xFF01), Is.EqualTo(0x11), "reads and other writes pass untouched");
            Assert.That(seen, Is.EqualTo(1), "a read is not a write");
        }

        /// <summary>
        /// A DMA write lands in the RAM under a ROM overlay, where the DMA read finds it, and is
        /// not heard by the write watch (the watch hears the processor, not the device).
        /// </summary>
        [Test]
        public void WriteVideoMemory_ReachesRamUnderAnOverlay_AndIsNotSeenByTheWatch()
        {
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0x0000, 0xFFFF, new byte[0x10000], false, "RAM");
            byte[] rom = new byte[0x100];
            rom[0] = 0xEA;
            bus.InstallOverlay(0xFF00, 0xFFFF, rom, readOnly: true, "ROM", enabled: true);
            int seen = 0;
            bus.SetMemoryIntercept(new MemoryWriteWatch(0xFF00, value => seen++));

            bus.WriteVideoMemory(0xFF00, 0x77);

            Assert.That(bus.ReadMemory(0xFF00), Is.EqualTo(0xEA), "the processor still reads the ROM");
            Assert.That(bus.ReadVideoMemory(0xFF00), Is.EqualTo(0x77), "the RAM under it took the DMA write");
            Assert.That(seen, Is.EqualTo(0), "a DMA write is not a processor write");
        }
    }
}
