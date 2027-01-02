//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Memory;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// Whoever listens to <see cref="SystemBus.MemoryAccessed"/> hears an access to a memory space as they hear one on the
    /// flat bus: each byte with its address and value, from the lowest address up, and here with the number of the space.
    /// The physical data breakpoints of the debugger listen there.
    /// </summary>
    [TestFixture]
    public class PhysicalAccessEventTests
    {
        private const int Space = 1;
        private const uint Ram = 0x1000;
        private const uint Rom = 0x2000;
        private const uint Chip = 0x3000;
        private const uint Nothing = 0x5000;

        private readonly List<string> _heard = new List<string>();
        private SystemBus _bus = null!;

        /// <summary>
        /// Makes a bus with the same RAM, ROM and chip on the flat bus and in space 1.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _heard.Clear();
            _bus = new SystemBus();
            _bus.ConfigureMemorySpaces("zero", "one");
            _bus.InstallFastMemory(Ram, Ram + 0xFFF, new byte[0x1000], false, "ram");
            _bus.InstallSpaceFastMemory(Space, Ram, Ram + 0xFFF, new byte[0x1000], false, "ram");
            byte[] rom = new byte[0x1000];
            for (int i = 0; i < rom.Length; i++) rom[i] = (byte)(i * 5 + 1);
            _bus.InstallFastMemory(Rom, Rom + 0xFFF, rom, true, "rom");
            _bus.InstallSpaceFastMemory(Space, Rom, Rom + 0xFFF, rom, true, "rom");
            _bus.AttachMemoryDevice(new Cells());
            _bus.GetSpaceMapper(Space).InstallDevice(new Cells(), "cells");
        }

        /// <summary>
        /// Every kind of access tells the same on the flat bus and in the space.
        /// </summary>
        /// <param name="bytes">
        /// How wide the access is.
        /// </param>
        /// <param name="isWrite">
        /// True for writes.
        /// </param>
        /// <param name="bigEndian">
        /// The byte order of the bus.
        /// </param>
        [Test]
        public void AnAccessToASpace_IsToldAsOneOnTheFlatBus([Values(1, 2, 4)] int bytes, [Values] bool isWrite, [Values] bool bigEndian)
        {
            _bus.SetEndian(bigEndian ? Endian.BigEndian : Endian.LittleEndian);
            _bus.MemoryAccessed += Hear;
            // In the middle of each, over the border of RAM and ROM and of ROM and chip, and where nothing is.
            foreach (uint address in new[] { Ram + 4, Rom + 4, Chip + 4, Rom - 2, Chip - 2, Nothing })
            {
                string[] flat = Told(() => Access(address, bytes, isWrite, false));
                string[] space = Told(() => Access(address, bytes, isWrite, true));
                Assert.That(space, Is.EqualTo(flat), $"at {address:X}");
                Assert.That(space, Has.Length.EqualTo(bytes));
            }
        }

        /// <summary>
        /// The number of the space comes with it, and nobody is told after the last listener has gone, or of a look.
        /// </summary>
        [Test]
        public void TheSpaceIsNamed_AndALookIsNotTold()
        {
            List<int> spaces = new List<int>();
            MemoryAccessedHandler note = (_, space, _, _, _, _) => spaces.Add(space);
            _bus.ReadPhysical16(Ram, Space);
            _bus.MemoryAccessed += note;
            _bus.ReadPhysical(Ram, 0);
            _bus.WritePhysical16(Ram, Space, 1);
            _bus.PeekPhysical32(Ram, Space);
            _bus.MemoryAccessed -= note;
            _bus.WritePhysical32(Ram, Space, 1);
            Assert.That(spaces, Is.EqualTo(new[] { 0, Space, Space }));
        }

        /// <summary>
        /// A write is in the memory when it is told of, and one that ends in a bus error is not told.
        /// </summary>
        [Test]
        public void AWrite_IsDoneWhenItIsTold()
        {
            uint seen = 0;
            _bus.SetEndian(Endian.BigEndian);
            _bus.MemoryAccessed += (_, _, _, _, _, _) => seen = _bus.PeekPhysical32(Ram, Space);
            _bus.WritePhysical32(Ram, Space, 0x12345678);
            Assert.That(seen, Is.EqualTo(0x12345678));
            seen = 0;
            _bus.SetSpaceUnmappedAccessHandler(Space, (_, _, _) => throw new InvalidOperationException());
            Assert.Throws<InvalidOperationException>(() => _bus.WritePhysical(Nothing, Space, 1));
            Assert.Throws<InvalidOperationException>(() => _bus.ReadPhysical32(Nothing, Space));
            Assert.That(seen, Is.Zero);
        }

        private string[] Told(Action access)
        {
            _heard.Clear();
            access();
            return _heard.ToArray();
        }

        private void Hear(uint address, int space, byte value, bool isWrite, string deviceName, MemoryAccessType accessType)
            => _heard.Add($"{address:X} {value:X2} {(isWrite ? "write" : "read")} {deviceName} {accessType}");

        private void Access(uint address, int bytes, bool isWrite, bool inSpace)
        {
            uint value = 0xA1B2C3D4;
            switch (bytes)
            {
                case 1 when isWrite && inSpace: _bus.WritePhysical(address, Space, (byte)value); break;
                case 1 when isWrite: _bus.WriteMemory(address, (byte)value); break;
                case 1 when inSpace: _bus.ReadPhysical(address, Space); break;
                case 1: _bus.ReadMemory(address); break;
                case 2 when isWrite && inSpace: _bus.WritePhysical16(address, Space, (ushort)value); break;
                case 2 when isWrite: _bus.WriteMemory16(address, (ushort)value); break;
                case 2 when inSpace: _bus.ReadPhysical16(address, Space); break;
                case 2: _bus.ReadMemory16(address); break;
                case 4 when isWrite && inSpace: _bus.WritePhysical32(address, Space, value); break;
                case 4 when isWrite: _bus.WriteMemory32(address, value); break;
                case 4 when inSpace: _bus.ReadPhysical32(address, Space); break;
                default: _bus.ReadMemory32(address); break;
            }
        }

        // A chip whose registers read as their address.
        private sealed class Cells : IMemoryDevice
        {
            public string Name => "cells";

            public string ChipType => "test";

            public bool IsEnabled { get; set; } = true;

            public uint StartAddress => Chip;

            public uint EndAddress => Chip + 0xFFF;

            public uint Size => 0x1000;

            public ushort MemoryType { get; set; }

            public void Reset()
            {
            }

            public bool IsMappedAddress(uint address) => address - Chip < 0x1000;

            public byte ReadByte(uint address) => (byte)address;

            public byte PeekByte(uint address) => ReadByte(address);

            public void WriteByte(uint address, byte value)
            {
            }
        }
    }
}
