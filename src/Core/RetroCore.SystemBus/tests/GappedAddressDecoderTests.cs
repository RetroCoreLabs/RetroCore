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
    /// A look through <see cref="GappedAddressDecoder"/> stays a look: the chip behind it is asked for
    /// its peek, never read.
    /// </summary>
    [TestFixture]
    public class GappedAddressDecoderTests
    {
        /// <summary>
        /// A chip of sixteen registers that counts its reads and tells a look from a read by the value.
        /// </summary>
        private sealed class CountingChip : IMemoryDevice
        {
            public int Reads;

            public string Name => "counting chip";
            public string ChipType => "counting chip";
            public bool IsEnabled { get; set; } = true;
            public uint StartAddress => 0x4000;
            public uint EndAddress => 0x400F;
            public uint Size => 16;
            public ushort MemoryType { get; set; }
            public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;
            public byte ReadByte(uint address) { Reads++; return (byte)(0x80 | (address & 0xF)); }
            public byte PeekByte(uint address) => (byte)(0x40 | (address & 0xF));
            public void WriteByte(uint address, byte value) { }
            public void Reset() { }
        }

        /// <summary>
        /// The registers lie at every second address, as the serial chip of the ACCP card does.
        /// </summary>
        [Test]
        public void PeekByte_AsksTheChipForItsPeek_AtTheSameRegister()
        {
            CountingChip chip = new CountingChip();
            IMemoryDevice decoder = new GappedAddressDecoder(chip, 0x20_0000, 0x20_001F, shift: 1, mask: 0xF);

            Assert.That(decoder.PeekByte(0x20_0006), Is.EqualTo(0x43));
            Assert.That(chip.Reads, Is.Zero, "a look reads nothing");
            Assert.That(decoder.ReadByte(0x20_0006), Is.EqualTo(0x83));
        }
    }
}
