//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// The clocks and interrupt lines a machine writes in its fluent chain reach the bus as written, and
    /// a mistake in them stops with an error.
    /// </summary>
    [TestFixture]
    public class MachineBuilderWiringTests
    {
        private const double Clock = 985_248;

        [Test]
        public void Clocks_KeepOrderNameAndRate()
        {
            Part first = new Part();
            Part slow = new Part();
            Part last = new Part();

            SystemBus bus = new MachineBuilder().Memory().Ram(0, 0xFF, "RAM")
                .Clocks(Clock)
                    .Chip(first, "first")
                    .Chip(slow, "slow", Clock / 512)
                    .Last(last, "last")
                .Build();

            BoardWiring wiring = bus.Wiring!;
            Assert.That(wiring.ClockHz, Is.EqualTo(Clock));
            Assert.That(wiring.Clocked, Has.Count.EqualTo(3));
            AssertPart(wiring.Clocked[0], first, "first", Clock);
            AssertPart(wiring.Clocked[1], slow, "slow", Clock / 512);
            AssertPart(wiring.Clocked[2], last, "last", Clock);
        }

        [Test]
        public void Interrupts_KeepWhichPartIsOnWhichLine()
        {
            InterruptPin a = new InterruptPin();
            InterruptPin b = new InterruptPin();
            InterruptPin c = new InterruptPin();

            SystemBus bus = new MachineBuilder().Clocks(Clock).Interrupts().Irq(a, b).Nmi(c).Build();

            Assert.That(bus.Wiring!.Irq, Is.EqualTo(new IInterruptSource[] { a, b }));
            Assert.That(bus.Wiring!.Nmi, Is.EqualTo(new IInterruptSource[] { c }));
        }

        [Test]
        public void ClockedAndUnclockedChips_AreListedOnTheBusInOrder()
        {
            Part clocked = new Part();
            Part unclocked = new Part();

            SystemBus bus = new MachineBuilder().Clocks(Clock).Chip(clocked, "clocked").Unclocked(unclocked).Build();

            Assert.That(bus.GetRegisteredDevices(), Is.EqualTo(new IChip[] { clocked, unclocked }));
        }

        [Test]
        public void AChipInTheMemoryMapAndTheClockList_IsResetOnce()
        {
            MappedPart mapped = new MappedPart();
            SystemBus bus = new MachineBuilder().Memory().Chip(mapped, "mapped").Memory().Clocks(Clock).Chip(mapped, "mapped").Build();

            bus.Reset();

            Assert.That(mapped.Resets, Is.EqualTo(1));
        }

        [Test]
        public void ARateAboveTheBoardClock_IsRefusedAndNamesThePart()
        {
            ArgumentOutOfRangeException error = Assert.Throws<ArgumentOutOfRangeException>(
                () => new MachineBuilder().Clocks(Clock).Chip(new Part(), "too fast", Clock + 1))!;
            Assert.That(error.Message, Does.Contain("too fast"));
        }

        [TestCase(0.0)]
        [TestCase(-1.0)]
        [TestCase(double.NaN)]
        public void ARateOrClockThatIsNotAboveZero_IsRefused(double hz)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new MachineBuilder().Clocks(hz));
            Assert.Throws<ArgumentOutOfRangeException>(() => new MachineBuilder().Clocks(Clock).Chip(new Part(), "part", hz));
        }

        [Test]
        public void TheSamePartTwice_IsRefused()
        {
            Part part = new Part();
            InterruptPin pin = new InterruptPin();
            Assert.Throws<InvalidOperationException>(() => new MachineBuilder().Clocks(Clock).Chip(part, "one").Chip(part, "two"));
            Assert.Throws<InvalidOperationException>(() => new MachineBuilder().Interrupts().Irq(pin, pin));
        }

        [Test]
        public void APartAfterTheLastOne_IsRefused()
        {
            Assert.Throws<InvalidOperationException>(() => new MachineBuilder().Clocks(Clock).Last(new Part(), "last").Chip(new Part(), "late"));
        }

        [Test]
        public void ASecondBoardClock_IsRefused()
        {
            Assert.Throws<InvalidOperationException>(() => new MachineBuilder().Clocks(Clock).Memory().Clocks(Clock * 2));
        }

        private static void AssertPart(ClockedPart part, ISchedulableDevice device, string name, double hz)
        {
            Assert.That(part.Device, Is.SameAs(device));
            Assert.That(part.Name, Is.EqualTo(name));
            Assert.That(part.FrequencyHz, Is.EqualTo(hz));
        }

        private class Part : IChip, ISchedulableDevice
        {
            public int Resets { get; private set; }
            public string Name => "part";
            public string ChipType => "TEST";
            public bool IsEnabled { get; set; } = true;
            public void Reset() => Resets++;
            public void Clock(in SchedulerTick tick) { }
        }

        private sealed class MappedPart : Part, IMemoryDevice
        {
            public uint StartAddress => 0x100;
            public uint EndAddress => 0x1FF;
            public uint Size => 0x100;
            public ushort MemoryType { get; set; }
            public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;
            public byte ReadByte(uint address) => 0;

            public byte PeekByte(uint address) => ReadByte(address);
            public void WriteByte(uint address, byte value) { }
        }
    }
}
