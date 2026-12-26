//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// Tests the fluent <c>MemoryBuilder.Device(...).Mirror(mask)</c> /
    /// <c>MemoryBuilder.Chip(...).Mirror(mask)</c> API — the builder-level equivalent of
    /// MAME's <c>map(...).mirror(mask)</c> and of
    /// <see cref="SystemBus.AttachMirroredMemoryDevice"/>. A mirrored device answers at the
    /// canonical window AND every address-bit alias implied by the mask, folded back to the
    /// canonical register; a non-mirrored device answers only at the canonical window.
    /// </summary>
    [TestFixture]
    public class MachineBuilderMirrorTests
    {
        // Canonical Mac IIci VIA1-style window + MAME's 0x00F00000 I/O mirror mask.
        private const uint Start = 0x50F00000u;
        private const uint End = 0x50F01FFFu;
        private const uint Mirror = 0x00F00000u;

        [Test]
        public void Device_Mirror_AnswersAtCanonicalAndAllAliases_FoldedToCanonicalRegister()
        {
            RegisterWindowDevice dev = new RegisterWindowDevice(Start, End);
            SystemBus bus = new MachineBuilder()
                .Memory()
                    .Device(dev, "VIA1").Mirror(Mirror)
                .Build();

            // Write through the bare 0x500 alias; it must land in the canonical register.
            bus.WriteMemory(0x50000204u, 0x42);
            Assert.That(bus.ReadMemory(0x50F00204u), Is.EqualTo((byte)0x42), "bare-alias write reaches the canonical 0x50F register");
            Assert.That(bus.ReadMemory(0x50A00204u), Is.EqualTo((byte)0x42), "and is readable through the 0x50A alias");
            Assert.That(bus.ReadMemory(0x50100204u), Is.EqualTo((byte)0x42), "and through the 0x501 alias");

            // A write through the canonical window is visible at the aliases too.
            bus.WriteMemory(0x50F00010u, 0x99);
            Assert.That(bus.ReadMemory(0x50000010u), Is.EqualTo((byte)0x99));
            Assert.That(bus.ReadMemory(0x50F00010u), Is.EqualTo((byte)0x99));
        }

        [Test]
        public void Device_WithoutMirror_AnswersOnlyAtCanonicalWindow()
        {
            RegisterWindowDevice dev = new RegisterWindowDevice(Start, End);
            SystemBus bus = new MachineBuilder()
                .Memory()
                    .Device(dev, "VIA1")
                .Build();

            bus.WriteMemory(0x50F00204u, 0x42);
            Assert.That(bus.ReadMemory(0x50F00204u), Is.EqualTo((byte)0x42), "canonical read works");
            // The bare 0x500 alias is NOT mapped → unmapped open-bus default (0xFF).
            Assert.That(bus.ReadMemory(0x50000204u), Is.EqualTo((byte)0xFF), "no mirror: 0x500 alias is unmapped");
            Assert.That(bus.ReadMemory(0x50A00204u), Is.EqualTo((byte)0xFF), "no mirror: 0x50A alias is unmapped");
        }

        [Test]
        public void Chip_Mirror_AnswersAtAliases()
        {
            RegisterWindowDevice chip = new RegisterWindowDevice(Start, End);
            SystemBus bus = new MachineBuilder()
                .Memory()
                    .Chip(chip, "RBV").Mirror(Mirror)
                .Build();

            bus.WriteMemory(0x50A00100u, 0x5A);
            Assert.That(bus.ReadMemory(0x50F00100u), Is.EqualTo((byte)0x5A), "chip mirror: 0x50A write reaches canonical");
            Assert.That(bus.ReadMemory(0x50000100u), Is.EqualTo((byte)0x5A), "chip mirror: readable at bare alias");
        }

        [Test]
        public void Mirror_DoesNotAliasBitsOutsideTheMask()
        {
            RegisterWindowDevice dev = new RegisterWindowDevice(Start, End);
            SystemBus bus = new MachineBuilder()
                .Memory()
                    .Device(dev, "VIA1").Mirror(Mirror)
                .Build();

            bus.WriteMemory(0x50F00204u, 0x42);
            // Bit 24 (0x51000000) is outside the 0x00F00000 mask → NOT an alias → unmapped.
            Assert.That(bus.ReadMemory(0x51000204u), Is.EqualTo((byte)0xFF), "bit outside the mask is not mirrored");
            // Past the 0x2000-byte window in an alias is also unmapped.
            Assert.That(bus.ReadMemory(0x50002000u), Is.EqualTo((byte)0xFF), "past the window in the bare alias is unmapped");
        }

        [Test]
        public void Mirror_WithoutPrecedingDevice_Throws()
        {
            Assert.Throws<InvalidOperationException>(() =>
                new MachineBuilder().Memory().Mirror(Mirror).Build());
        }

        // A small memory-mapped device backed by a register array, implementing both
        // IMemoryDevice (so it can be mapped) and IChip (so it can go through .Chip()).
        private sealed class RegisterWindowDevice : IMemoryDevice, IChip
        {
            private readonly byte[] _regs;

            public RegisterWindowDevice(uint start, uint end)
            {
                StartAddress = start;
                EndAddress = end;
                _regs = new byte[end - start + 1];
            }

            public uint StartAddress { get; }
            public uint EndAddress { get; }
            public uint Size => EndAddress - StartAddress + 1;
            public string Name => "RegWindow";
            public string ChipType => "RegWindow";
            public bool IsEnabled { get; set; } = true;
            public ushort MemoryType { get; set; }

            public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;
            public byte ReadByte(uint address) => _regs[address - StartAddress];
            public byte PeekByte(uint address) => _regs[address - StartAddress];
            public void WriteByte(uint address, byte value) => _regs[address - StartAddress] = value;
            public void Reset() => Array.Clear(_regs, 0, _regs.Length);
            public ChipAttribute? GetChipMetadata() => null;
        }
    }
}
