//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.SystemBus.Memory;
using RetroCore.SystemBus.Paging;
using NUnit.Framework;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// Covers the two silent assumptions the paging build path used to carry: that a machine
    /// declares exactly one RAM region, and that its memory-mapped I/O starts at $FF00.
    ///
    /// <para>Only the C128 reaches this path today, and it satisfies both by accident, so neither
    /// assumption had a way to announce itself. The first one silently produced a wrong memory
    /// map; the second baked a Commodore address into the shared builder.</para>
    /// </summary>
    [TestFixture]
    public class MachineBuilderPagingTests
    {
        /// <summary>One RAM region is the supported shape — it must build and serve reads.</summary>
        [Test]
        public void Paging_SingleRamRegion_Builds()
        {
            FakeBankController controller = new FakeBankController();
            byte[] rom = new byte[0x1000];

            MachineBuilder builder = new MachineBuilder();
            builder.Memory()
                   .Ram(0x0000, 0xFFFF, "RAM")
                   .BankedRegion("KERNAL", 0xE000, 0xEFFF).Rom(rom).OrRam().ControlledBy(controller);

            SystemBus bus = builder.Build();

            Assert.That(bus, Is.Not.Null);
            Assert.That(builder.PagedMemory, Is.Not.Null, "A banked region must take the paging build path.");
            Assert.That(builder.PagedMemory!.GetBaseRAM(), Is.Not.Null, "The single RAM region must become base RAM.");
        }

        /// <summary>
        /// A second RAM region cannot be served — PagedMemoryMapper holds one base-RAM reference.
        /// It must fail loudly at build time rather than drop the extra region and hand back a
        /// machine whose memory map is quietly wrong.
        /// </summary>
        [Test]
        public void Paging_SecondRamRegion_ThrowsInsteadOfBeingDropped()
        {
            FakeBankController controller = new FakeBankController();
            byte[] rom = new byte[0x1000];

            MachineBuilder builder = new MachineBuilder();
            builder.Memory()
                   .Ram(0x0000, 0x7FFF, "RAM_LOW")
                   .Ram(0x8000, 0xDFFF, "RAM_HIGH")
                   .BankedRegion("KERNAL", 0xE000, 0xEFFF).Rom(rom).OrRam().ControlledBy(controller);

            InvalidOperationException? ex = Assert.Throws<InvalidOperationException>(() => builder.Build());
            Assert.That(ex!.Message, Does.Contain("one base-RAM region"),
                "The failure must name the actual limitation so the next machine author can act on it.");
        }

        /// <summary>The MMIO promotion threshold defaults to the C64/C128 top page but is overridable.</summary>
        [Test]
        public void Paging_MmioPromotionThreshold_IsConfigurable()
        {
            FakeBankController controller = new FakeBankController();
            byte[] rom = new byte[0x1000];

            // A device at $D000 — below the $FF00 default, so it only auto-promotes to I/O
            // priority when the machine lowers the threshold.
            MachineBuilder builder = new MachineBuilder();
            builder.WithMmioPromotionThreshold(0xD000);
            builder.Memory()
                   .Ram(0x0000, 0xFFFF, "RAM")
                   .Device(new FakeIoDevice(0xD000, 0xD00F, "IO"), "IO")
                   .BankedRegion("KERNAL", 0xE000, 0xEFFF).Rom(rom).OrRam().ControlledBy(controller);

            builder.Build();

            Assert.That(builder.PagedMemory, Is.Not.Null);
            // The device answers at $D000 because it was promoted to I/O priority; with the
            // default $FF00 threshold it would have been left to base RAM instead.
            Assert.That(builder.PagedMemory!.ReadByte(0xD000), Is.EqualTo((byte)0x5A));
        }

        /// <summary>
        /// The RAM behind the paging is empty after the bus is told to forget, as after a power cycle.
        /// The ROM that lies over it keeps its contents.
        /// </summary>
        [Test]
        public void ClearVolatileMemory_EmptiesTheRamBehindThePaging_AndKeepsTheRom()
        {
            FakeBankController controller = new FakeBankController();
            byte[] rom = new byte[0x1000];
            rom[0] = 0xA9;

            MachineBuilder builder = new MachineBuilder();
            builder.WithCpuType(CpuArchitecture.MOS6502);
            builder.Memory()
                .Ram(0x0000, 0x1FFFF, "RAM")
                .BankedRegion("ROM", 0xE000, 0xEFFF).Rom(rom).OrRam().ControlledBy(controller);

            SystemBus bus = builder.Build();
            RAM ram = (RAM)builder.PagedMemory!.GetBaseRAM()!;
            bus.WriteMemory(0x1234, 0x55);
            ram.RawData[0x1FFFF] = 0x66;
            Assert.That(bus.ReadMemory(0x1234), Is.EqualTo((byte)0x55));

            bus.ClearVolatileMemory();

            Assert.That(bus.ReadMemory(0x1234), Is.Zero);
            Assert.That(ram.RawData[0x1FFFF], Is.Zero, "The part the processor reaches only through a bank must be empty too.");
            Assert.That(rom[0], Is.EqualTo((byte)0xA9));
        }

        private sealed class FakeBankController : IBankController
        {
            public int Bank { get; set; }
            public int GetActiveBankForRegion(string regionName) => Bank;
            public void SetActiveBankForRegion(string regionName, int bankId) { Bank = bankId; }
        }

        /// <summary>Minimal memory-mapped device that answers a fixed byte, so promotion is observable.</summary>
        private sealed class FakeIoDevice : IMemoryDevice
        {
            public FakeIoDevice(uint start, uint end, string name)
            {
                StartAddress = start;
                EndAddress = end;
                Name = name;
            }

            public string Name { get; }
            public string ChipType => "FakeIo";
            public uint StartAddress { get; }
            public uint EndAddress { get; }
            public uint Size => EndAddress - StartAddress + 1;
            public ushort MemoryType { get => 0; set { } }
            public bool IsEnabled { get => true; set { } }
            public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;
            public byte ReadByte(uint address) => 0x5A;

            public byte PeekByte(uint address) => ReadByte(address);
            public void WriteByte(uint address, byte value) { }
            public void Reset() { }
        }
    }
}
