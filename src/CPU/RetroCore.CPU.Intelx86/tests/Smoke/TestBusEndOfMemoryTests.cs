//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Smoke
{
    /// <summary>
    /// The test memory <see cref="TestBus"/> at its last bytes. A byte access past the end comes back at
    /// address 0, and a 16-bit or 32-bit access must be the same bytes as the byte accesses one by one. It
    /// used to run off the end of the array and throw, so no test could place a word on the last byte.
    /// </summary>
    [TestFixture]
    public class TestBusEndOfMemoryTests
    {
        private const int Size = 0x100000;
        private const uint LastByte = Size - 1;

        /// <summary>
        /// A 16-bit read on the last byte takes its high byte from address 0.
        /// </summary>
        [Test]
        public void Read16OnTheLastByteTakesTheHighByteFromAddressZero()
        {
            TestBus bus = new TestBus(Size);
            bus.Memory[LastByte] = 0x34;
            bus.Memory[0] = 0x12;

            Assert.That(bus.ReadMemory16(LastByte), Is.EqualTo(0x1234));
        }

        /// <summary>
        /// A 16-bit write on the last byte puts its high byte at address 0.
        /// </summary>
        [Test]
        public void Write16OnTheLastByteWritesTheHighByteToAddressZero()
        {
            TestBus bus = new TestBus(Size);

            bus.WriteMemory16(LastByte, 0xBEEF);

            Assert.That(bus.Memory[LastByte], Is.EqualTo(0xEF));
            Assert.That(bus.Memory[0], Is.EqualTo(0xBE));
        }

        /// <summary>
        /// A 32-bit read that starts 1, 2 or 3 bytes before the end is the four byte reads.
        /// </summary>
        /// <param name="bytesBeforeEnd">
        /// How many of the four bytes are still inside the memory.
        /// </param>
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void Read32AcrossTheEndIsTheFourByteReads(int bytesBeforeEnd)
        {
            TestBus bus = new TestBus(Size);
            uint start = (uint)(Size - bytesBeforeEnd);
            for (uint i = 0; i < 4; i++)
            {
                bus.WriteMemory(start + i, (byte)(0x11 * (i + 1)));
            }

            Assert.That(bus.ReadMemory32(start), Is.EqualTo(0x44332211u));
        }

        /// <summary>
        /// A 32-bit write that starts 1, 2 or 3 bytes before the end is the four byte writes.
        /// </summary>
        /// <param name="bytesBeforeEnd">
        /// How many of the four bytes are still inside the memory.
        /// </param>
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void Write32AcrossTheEndIsTheFourByteWrites(int bytesBeforeEnd)
        {
            TestBus bus = new TestBus(Size);
            uint start = (uint)(Size - bytesBeforeEnd);

            bus.WriteMemory32(start, 0x44332211u);

            for (uint i = 0; i < 4; i++)
            {
                Assert.That(bus.ReadMemory(start + i), Is.EqualTo((byte)(0x11 * (i + 1))), "byte " + i);
            }
        }

        /// <summary>
        /// An access that is wholly inside the memory is not changed by the rule for the end.
        /// </summary>
        [Test]
        public void AccessInsideTheMemoryIsLittleEndian()
        {
            TestBus bus = new TestBus(Size);

            bus.WriteMemory32(0x1000, 0xA1B2C3D4u);

            Assert.That(bus.Memory[0x1000], Is.EqualTo(0xD4));
            Assert.That(bus.Memory[0x1003], Is.EqualTo(0xA1));
            Assert.That(bus.ReadMemory16(0x1002), Is.EqualTo(0xA1B2));
            Assert.That(bus.ReadMemory32(0x1000), Is.EqualTo(0xA1B2C3D4u));
        }
    }
}
