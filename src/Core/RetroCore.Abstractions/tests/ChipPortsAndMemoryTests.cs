//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Registers on the ports of a chip that has memory on the bus as well.
    /// </summary>
    [TestFixture]
    public sealed class ChipPortsAndMemoryTests
    {
        private enum PortRegister
        {
            [System.ComponentModel.Description("Status")]
            [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
            Status = 2,

            [System.ComponentModel.Description("Counter")]
            [ChipRegisterWidth(2)]
            Counter = 4,
        }

        [Chip(0, Name = "Both")]
        [ChipRegisterMap(typeof(PortRegister), OnPorts = true, ByteOrder = RegisterByteOrder.LittleEndian)]
        private sealed class Both : IMemoryDevice, IIODevice
        {
            public readonly byte[] Ports = new byte[] { 0x10, 0x11, 0x12, 0x13, 0x14, 0x15 };
            public int Reads;
            public int MemoryAccesses;
            public string Name => "both";
            public string ChipType => "both";
            public bool IsEnabled { get; set; } = true;
            public uint StartAddress => 0x4000;
            public uint EndAddress => 0x7FFF;
            public uint Size => 0x4000;
            public ushort MemoryType { get; set; }
            public uint StartPort => 0x80;
            public uint EndPort => 0x85;
            public void Reset() { }
            public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;
            public bool IsMappedPort(uint port) => port >= StartPort && port <= EndPort;

            public byte ReadByte(uint address)
            {
                MemoryAccesses++;
                return 0xEE;
            }

            public byte PeekByte(uint address) => ReadByte(address);

            public void WriteByte(uint address, byte value) => MemoryAccesses++;
            public byte PeekPort(uint port) => Ports[port - StartPort];

            public byte ReadPort(uint port)
            {
                Reads++;
                return Ports[port - StartPort];
            }

            public void WritePort(uint port, byte value) => Ports[port - StartPort] = value;
        }

        /// <summary>
        /// Looking, reading and writing go to the ports, and never to the memory of the chip.
        /// </summary>
        [Test]
        public void ARegisterOnThePorts_IsReadAndWrittenThere()
        {
            Both chip = new Both();
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(chip);
            Assert.That(registers.Length, Is.EqualTo(2));
            Assert.That(registers[0].OnPorts, Is.True);

            Assert.That(ChipRegisterInspection.ReadRegister(chip, registers[0], 0, live: false), Is.EqualTo(0x12UL));
            Assert.That(ChipRegisterInspection.ReadRegister(chip, registers[1], 0, live: false), Is.EqualTo(0x1514UL));
            Assert.That(chip.Reads, Is.Zero);
            Assert.That(ChipRegisterInspection.ReadRegister(chip, registers[1], 0, live: true), Is.EqualTo(0x1514UL));
            Assert.That(chip.Reads, Is.EqualTo(2));

            ChipRegisterInspection.WriteRegister(chip, registers[1], 0xABCD);
            Assert.That(chip.Ports[4], Is.EqualTo(0xCD));
            Assert.That(chip.Ports[5], Is.EqualTo(0xAB));
            ChipRegisterInspection.WriteRegister(chip, registers[0], 0x77);
            Assert.That(chip.Ports[2], Is.EqualTo(0x77));
            Assert.That(chip.MemoryAccesses, Is.Zero);
        }
    }
}
