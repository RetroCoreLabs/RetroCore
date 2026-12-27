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
    /// Fluent-builder tests. Exercises the end-to-end machine-compose path a
    /// new NuGet-ecosystem machine uses: <c>new MachineBuilder().WithCpuType(...)
    /// .Memory().Ram(...).ROM(...).LoadArray(...).IO().LambdaHandler(...).Build()</c>.
    /// </summary>
    [TestFixture]
    public class MachineBuilderTests
    {
        [Test]
        public void Build_WithRAMAndROM_ProducesBusThatReadsBoth()
        {
            byte[] rom = new byte[] { 0xC3, 0x00, 0x01 };
            SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.Z80)
                .Memory()
                    .Ram(0x0000, 0xFFFF, "RAM")
                    .ROM(0x0000, 0x0002, "Monitor").LoadArrayAsOverlay(rom, enabledAtBoot: true)
                .Build();

            Assert.That(bus.ReadMemory(0x0000), Is.EqualTo((byte)0xC3), "Overlay intercepts RAM reads.");
            bus.SetOverlayEnabled("Monitor", false);
            Assert.That(bus.ReadMemory(0x0000), Is.EqualTo((byte)0x00), "With overlay disabled, RAM shows through.");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Overlay_DropsWrites_OnlyWhenAsked_AndOnlyWhileEnabled(bool drops)
        {
            SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MC68000)
                .Memory()
                    .Ram(0x0000, 0xFFFF, "RAM")
                    .ROM(0x0000, 0x00FF, "Boot").LoadArrayAsOverlay(new byte[256], enabledAtBoot: true, dropsWrites: drops)
                .Build();
            int told = 0;
            bus.WriteMemory(0x10, 0x11);
            bus.WriteMemory16(0x12, 0x3344);
            bus.WriteMemory32(0x20, 0x11223344);
            // Half under the overlay, half behind it.
            bus.WriteMemory32(0xFE, 0x55667788);
            bus.MemoryAccessed += (address, space, value, isWrite, region, type) => told++;
            bus.WriteMemory(0x30, 0x99);
            Assert.That(told, Is.EqualTo(1), "a watchpoint sees the write, lost or not");

            bus.SetOverlayEnabled("Boot", false);
            Assert.That(bus.ReadMemory(0x10), Is.EqualTo(drops ? 0 : 0x11));
            Assert.That(bus.ReadMemory16(0x12), Is.EqualTo(drops ? 0 : 0x3344));
            Assert.That(bus.ReadMemory32(0x20), Is.EqualTo(drops ? 0u : 0x11223344u));
            Assert.That(bus.ReadMemory16(0xFE) == 0, Is.EqualTo(drops), "the half under the overlay");
            Assert.That(bus.ReadMemory16(0x100), Is.Not.Zero, "the half behind it");
            bus.WriteMemory32(0x10, 0xCAFEBABE);
            Assert.That(bus.ReadMemory32(0x10), Is.EqualTo(0xCAFEBABEu));
        }

        [Test]
        public void WithCpuType_Z80_AutoSets8BitIOPortMask()
        {
            byte captured = 0;
            SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.Z80)
                .IO()
                    .LambdaHandler(
                        startPort: 0x00,
                        endPort: 0xFF,
                        readHandler: port => (byte)port,
                        writeHandler: (port, value) => { captured = value; },
                        name: "port-latch")
                .Build();

            bus.WriteIO(0xAB34, 0x77);
            Assert.That(captured, Is.EqualTo((byte)0x77));
            Assert.That(bus.ReadIO(0xCD12), Is.EqualTo((byte)0x12), "Port address masked to 8 bits.");
        }

        [Test]
        public void Build_EmptyBuilder_ReturnsWorkingBusWithUnmappedReads()
        {
            SystemBus bus = new MachineBuilder().Build();
            Assert.That(bus.ReadMemory(0x0000), Is.EqualTo((byte)0xFF));
            Assert.That(bus.ReadIO(0x10), Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void LoadArray_LoadsRomViaFastPath()
        {
            byte[] rom = new byte[0x0800];
            for (int i = 0; i < rom.Length; i++) rom[i] = (byte)(i & 0xFF);
            SystemBus bus = new MachineBuilder()
                .Memory()
                    .ROM(0x0000, 0x07FF, "ROM").LoadArray(rom)
                .Build();
            Assert.That(bus.ReadMemory(0x0005), Is.EqualTo((byte)0x05));
            Assert.That(bus.IsROM(0x0005), Is.True);
        }

        [Test]
        public void Chain_MemoryAndIO_InterchangeableOrder()
        {
            SystemBus bus = new MachineBuilder()
                .IO()
                    .LambdaHandler(0x00, 0x00, p => 0x11, (p, v) => { }, "ioA")
                .Memory()
                    .Ram(0x0000, 0x0FFF, "RAM")
                .IO()
                    .LambdaHandler(0x01, 0x01, p => 0x22, (p, v) => { }, "ioB")
                .Build();
            Assert.That(bus.ReadIO(0x00), Is.EqualTo((byte)0x11));
            Assert.That(bus.ReadIO(0x01), Is.EqualTo((byte)0x22));
            bus.WriteMemory(0x0100, 0xAB);
            Assert.That(bus.ReadMemory(0x0100), Is.EqualTo((byte)0xAB));
        }
    }
}
