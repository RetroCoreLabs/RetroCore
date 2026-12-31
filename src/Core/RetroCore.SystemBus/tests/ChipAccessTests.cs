//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// A chip that uses the bus by itself is told apart from the processor, by the listeners and by the recorders.
    /// </summary>
    [TestFixture]
    public sealed class ChipAccessTests
    {
        [Test]
        public void AnAccessOfAChip_CarriesItsNumber_AndTheNextOneOfTheProcessorDoesNot()
        {
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0, 0xFF, new byte[0x100], isReadOnly: false, "ram");
            Assert.That(bus.AddChipOnBus("one"), Is.EqualTo(1));
            Assert.That(bus.AddChipOnBus("two"), Is.EqualTo(2));
            List<string> told = new List<string>();
            MemoryAccessedHandler listener = (address, _, value, isWrite, _, type) => told.Add($"{bus.AccessingChip} {address:X} {value:X} {isWrite} {type}");

            bus.WriteMemoryForChip(0x10, 0x55, 2);
            Assert.That(told, Is.Empty);
            bus.MemoryAccessed += listener;
            Assert.That(bus.ReadMemoryForChip(0x10, 1), Is.EqualTo(0x55));
            bus.WriteMemoryForChip(0x11, 0x66, 2);
            Assert.That(bus.ReadMemory(0x11), Is.EqualTo(0x66));
            bus.TellOfChipAccess(0x12, 0x77, isWrite: true, 2, "ram");
            bus.MemoryAccessed -= listener;
            Assert.That(bus.ReadMemoryForChip(0x12, 1), Is.Zero, "telling of an access makes none");

            Assert.That(told, Is.EqualTo(new[] { "1 10 55 False Read, DMA", "2 11 66 True Write, DMA", "0 11 66 False Read", "2 12 77 True Write, DMA" }));
        }

        [Test]
        public void ARecorderThatKnowsNoChips_GetsTheAccessAsDma()
        {
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0, 0xFF, new byte[0x100], isReadOnly: false, "ram");
            int chip = bus.AddChipOnBus("one");
            PlainRecorder recorder = new PlainRecorder();
            bus.MemoryStreamer = recorder;
            bus.WriteMemoryForChip(0x10, 0x55, chip);
            bus.ReadMemory(0x10);
            ((IMemoryStreamer)recorder).RecordChipAccess(0x20, 0x66, MemoryAccessType.Read, 3, chip);
            Assert.That(recorder.Seen, Is.EqualTo(new[] { "10 55 Write, DMA", "10 55 Read", "20 66 Read, DMA in 3" }));
        }

        private sealed class PlainRecorder : IMemoryStreamer
        {
            public List<string> Seen { get; } = new List<string>();

            public bool IsEnabled { get; set; } = true;

            public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType) => Seen.Add($"{address:X} {value:X} {accessType}");

            public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType, int space)
                => Seen.Add($"{address:X} {value:X} {accessType} in {space}");
        }
    }
}
