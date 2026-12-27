//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions;
using RetroCore.CPU.Base;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>
    /// Coverage of <see cref="BusDebugRegistry"/> — the machine-level bus-discovery surface the
    /// Avalonia bus-debug UI, unit tests and other tools read to find what can be traced on a machine.
    /// </summary>
    [TestFixture]
    public class BusDebugRegistryTests
    {
        /// <summary>Registered buses are enumerated in order, carrying name, kind and the instance.</summary>
        [Test]
        public void Register_EnumeratesNameKindAndInstance()
        {
            BusDebugRegistry registry = new BusDebugRegistry();
            object memory = new object();
            object iec = new object();
            registry.Register("Memory", BusKind.Memory, memory);
            registry.Register("IEC", BusKind.Iec, iec);

            Assert.That(registry.Buses.Count, Is.EqualTo(2));
            Assert.That(registry.Buses[0].Name, Is.EqualTo("Memory"));
            Assert.That(registry.Buses[0].Kind, Is.EqualTo(BusKind.Memory));
            Assert.That(registry.Buses[0].Bus, Is.SameAs(memory));
            Assert.That(registry.Buses[1].Kind, Is.EqualTo(BusKind.Iec));
            Assert.That(registry.Buses[1].Bus, Is.SameAs(iec));
        }

        /// <summary>A null bus is ignored (never registered).</summary>
        [Test]
        public void Register_NullBus_Ignored()
        {
            BusDebugRegistry registry = new BusDebugRegistry();
            registry.Register("Absent", BusKind.Scsi, null);
            Assert.That(registry.Buses.Count, Is.EqualTo(0));
        }

        /// <summary>Duplicate names are suffixed so multiple SCSI controllers stay uniquely named.</summary>
        [Test]
        public void Register_DuplicateNames_AreSuffixedForUniqueness()
        {
            BusDebugRegistry registry = new BusDebugRegistry();
            registry.Register("SCSI", BusKind.Scsi, new object());
            registry.Register("SCSI", BusKind.Scsi, new object());
            registry.Register("SCSI", BusKind.Scsi, new object());

            Assert.That(registry.Buses[0].Name, Is.EqualTo("SCSI"));
            Assert.That(registry.Buses[1].Name, Is.EqualTo("SCSI #1"));
            Assert.That(registry.Buses[2].Name, Is.EqualTo("SCSI #2"));
        }

        /// <summary>
        /// Trace times are the scheduler's, in cycles of the declared clock: a machine of 25 MHz whose
        /// scheduler ticks at 6.25 MHz has gone 1 ms after 6,250 ticks, whatever its CPU has counted.
        /// </summary>
        [Test]
        public void Clock_WithAScheduler_IsMachineTime()
        {
            ClockedMachine machine = new ClockedMachine(true);
            machine.Count(777);
            machine.DeviceScheduler!.ProcessTicks(6250);

            Assert.That(machine.DebugBuses.Clock!() / machine.CpuClockHz, Is.EqualTo(0.001).Within(1e-7));
        }

        /// <summary>A machine without a scheduler has no other time than its CPU's count, and that goes on counting.</summary>
        [Test]
        public void Clock_WithoutAScheduler_IsTheCpusCount()
        {
            ClockedMachine machine = new ClockedMachine(false);
            Assert.That(machine.DeviceScheduler, Is.Null, "precondition");
            machine.Count(100);
            Assert.That(machine.DebugBuses.Clock!(), Is.EqualTo(100UL));
            machine.Count(23);
            Assert.That(machine.DebugBuses.Clock(), Is.EqualTo(123UL));
            Assert.That(machine.Cpu.TraceClock!(), Is.EqualTo(123UL), "the CPU trace takes the same time");
        }

        /// <summary>A machine of 25 MHz whose CPU counts when told to.</summary>
        private sealed class ClockedMachine : MachineBase
        {
            public ClockedMachine(bool scheduled)
                : this(new MachineBaseTests.NullBus())
            {
                CpuClockHz = 25_000_000.0;
                if (scheduled)
                {
                    EnableDeviceScheduler(6_250_000.0);
                }
            }

            private ClockedMachine(MachineBaseTests.NullBus bus)
                : base(bus, new CounterCpu(bus))
            {
            }

            public void Count(int cycles) => ((CounterCpu)Cpu).Count(cycles);

            public override long Run(int maxInstructions) => 0;

            public override void Reset()
            {
            }
        }

        private sealed class CounterCpu : CpuBase
        {
            public CounterCpu(ISystemBus bus)
                : base(bus)
            {
            }

            public void Count(int cycles) => AccountCycles(cycles);
        }
    }
}
