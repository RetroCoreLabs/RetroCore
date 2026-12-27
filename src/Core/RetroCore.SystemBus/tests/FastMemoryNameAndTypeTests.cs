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
    /// What the bus answers about an address that lies in fast RAM or fast ROM (memory the
    /// builder puts on the bus as a plain byte array, which is nearly all RAM and ROM): the name
    /// it was declared with, and the machine's own memory type code.
    /// </summary>
    /// <remarks>
    /// The fault this guards against: <see cref="SystemBus.GetDeviceName"/> looked at memory
    /// devices only, so every address in fast RAM or ROM was reported as "Unmapped", while
    /// <see cref="SystemBus.GetMemoryType"/> for the same address did find the fast range.
    /// </remarks>
    [TestFixture]
    public class FastMemoryNameAndTypeTests
    {
        [Test]
        public void GetDeviceName_GivesTheNameOfFastRam()
        {
            SystemBus bus = new MachineBuilder()
                .Memory()
                    .Ram(0x0000, 0x7FFF, "Main RAM")
                .Build();

            Assert.That(bus.GetDeviceName(0x0100), Is.EqualTo("Main RAM"));
            Assert.That(bus.GetDeviceName(0x7FFF), Is.EqualTo("Main RAM"), "the last address of the range");
        }

        [Test]
        public void GetDeviceName_GivesTheNameOfFastRom_AndTellsTwoRangesApart()
        {
            SystemBus bus = new MachineBuilder()
                .Memory()
                    .Ram(0x0000, 0x7FFF, "Main RAM")
                    .ROM(0xE000, 0xFFFF, "KERNAL").LoadArray(new byte[0x2000])
                .Build();

            Assert.That(bus.GetDeviceName(0xE000), Is.EqualTo("KERNAL"));
            Assert.That(bus.GetDeviceName(0x0000), Is.EqualTo("Main RAM"));
        }

        [Test]
        public void GetDeviceName_SaysUnmapped_WhereNothingIs()
        {
            SystemBus bus = new MachineBuilder()
                .Memory()
                    .Ram(0x0000, 0x7FFF, "Main RAM")
                .Build();

            Assert.That(bus.GetDeviceName(0x8000), Is.EqualTo("Unmapped"));
        }

        [Test]
        public void Ram_DeclaredWithAMemoryType_AnswersItFromGetMemoryType()
        {
            byte[] main = new byte[0x1000];
            byte[] other = new byte[0x1000];
            SystemBus bus = new MachineBuilder()
                .Memory()
                    .Ram(0x0000, 0x0FFF, main, "Local RAM", memoryType: 0x08)
                    .Ram(0x1000, 0x1FFF, other, "Plain RAM")
                .Build();

            Assert.That(bus.GetMemoryType(0x0100), Is.EqualTo(0x08));
            Assert.That(bus.GetMemoryType(0x1100), Is.EqualTo(0), "no type given: 0, as before");

            // The type is a label only: the memory is the array that was handed in.
            bus.WriteMemory(0x0100, 0x5A);
            Assert.That(main[0x0100], Is.EqualTo(0x5A));
        }
    }
}
