//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

using RetroCore.Abstractions.Chips;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// A look by the debugger at a port goes to the part's own side-effect-free read, also when the
    /// part is on the ports through a helper.
    /// </summary>
    [TestFixture]
    public sealed class PortPeekTests
    {
        /// <summary>
        /// A chip with memory registers, put on the ports by the builder.
        /// </summary>
        [Test]
        public void AMemoryChipOnThePorts_IsPeeked()
        {
            SystemBus bus = new MachineBuilder().IO().Chip(new ClearOnReadChip(), "chip").Register().Build();
            IIODevice device = bus.GetIODevices()[0];
            Assert.That(device.PeekPort(0x40), Is.EqualTo((byte)0x80));
            Assert.That(device.PeekPort(0x40), Is.EqualTo((byte)0x80), "the first peek cleared nothing");
            Assert.That(device.ReadPort(0x40), Is.EqualTo((byte)0x80));
            Assert.That(device.PeekPort(0x40), Is.Zero, "the read cleared it");
        }

        /// <summary>
        /// A handler made of delegates: its own peek, or the read when it has none.
        /// </summary>
        [Test]
        public void ALambdaHandler_HasItsOwnPeek()
        {
            int reads = 0;
            LambdaIOHandler withPeek = new LambdaIOHandler(0, 3, port => { reads++; return 1; }, (port, value) => { }, "a", port => (byte)(port + 0x10));
            Assert.That(withPeek.PeekPort(2), Is.EqualTo((byte)0x12));
            Assert.That(reads, Is.Zero);
            Assert.That(withPeek.ReadPort(2), Is.EqualTo((byte)1));

            LambdaIOHandler without = new LambdaIOHandler(0, 3, port => 7, (port, value) => { }, "b");
            Assert.That(without.PeekPort(0), Is.EqualTo((byte)7));
        }

        // One status register at 40h that a read clears.
        private sealed class ClearOnReadChip : IChip, IMemoryDevice
        {
            private byte _status = 0x80;

            public string Name => "clear-on-read";
            public string ChipType => "Test";
            public bool IsEnabled { get; set; } = true;
            public uint StartAddress => 0x40;
            public uint EndAddress => 0x40;
            public uint Size => 1;
            public ushort MemoryType { get; set; }
            public bool IsMappedAddress(uint address) => address == 0x40;
            public byte PeekByte(uint address) => _status;

            public byte ReadByte(uint address)
            {
                byte value = _status;
                _status = 0;
                return value;
            }

            public void WriteByte(uint address, byte value)
            {
            }

            public void Reset()
            {
            }
        }
    }
}
