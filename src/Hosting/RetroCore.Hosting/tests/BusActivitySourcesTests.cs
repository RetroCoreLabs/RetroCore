//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Buses.ATA;
using RetroCore.Buses.Econet;
using RetroCore.Buses.IEC;
using RetroCore.Hosting.Tests.Fakes;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// Pins the one place a host maps registered debug buses to activity sources: every kind the
    /// registry can hold gets a source of the matching type, in registry order, and an entry whose
    /// object is not the expected bus type is skipped rather than thrown on.
    /// </summary>
    [TestFixture]
    public class BusActivitySourcesTests
    {
        private sealed class BusyMachine : MachineBase
        {
            public BusyMachine() : base(new NullBus(), new StubCpu(new NullBus()))
            {
            }

            public override long Run(int maxInstructions) { return 0; }
            public override void Reset() { }
        }

        // A bus's own source, as the ISA bus registers it.
        private sealed class OwnSource : BusActivitySourceBase
        {
            public OwnSource() : base("ISA", "Port", 0x10000, BusActivityKind.IoRead)
            {
            }

            protected override void OnAttach() { }
            protected override void OnDetach() { }
        }

        [Test]
        public void EveryRegisteredBusKindGetsASourceInRegistryOrder()
        {
            BusyMachine machine = new BusyMachine();
            machine.DebugBuses.Register("IEC", BusKind.Iec, new IECBus());
            machine.DebugBuses.Register("IDE", BusKind.Ata, new AtaBus());
            machine.DebugBuses.Register("Econet", BusKind.Econet, new EconetBus());

            List<IBusActivitySource> sources = BusActivitySources.ForMachine(machine);

            // MachineBase registers the memory bus itself, so it comes first.
            Assert.That(sources.Count, Is.EqualTo(4));
            Assert.That(sources[0].Name, Is.EqualTo("Memory"));
            Assert.That(sources[0].PositionLabel, Is.EqualTo("Address"));
            Assert.That(sources[1], Is.TypeOf<IecBusActivitySource>());
            Assert.That(sources[2], Is.TypeOf<AtaBusActivitySource>());
            Assert.That(sources[3], Is.TypeOf<EconetBusActivitySource>());
            Assert.That(sources[3].Extent, Is.EqualTo(256UL));
        }

        [Test]
        public void AnEntryWithTheWrongObjectTypeIsSkipped()
        {
            BusyMachine machine = new BusyMachine();
            machine.DebugBuses.Register("Odd", BusKind.Scsi, new object());

            List<IBusActivitySource> sources = BusActivitySources.ForMachine(machine);
            Assert.That(sources.Count, Is.EqualTo(1), "only the memory bus; the odd entry is skipped, not thrown on");
        }

        /// <summary>
        /// An ISA entry holds the bus's own source, and every scan hands out that same object,
        /// never a new one: the window and the bus.* commands must share one on/off switch.
        /// </summary>
        [Test]
        public void AnIsaEntryIsHandedOutAsItIs_TheSameObjectEveryScan()
        {
            BusyMachine machine = new BusyMachine();
            OwnSource own = new OwnSource();
            machine.DebugBuses.Register("ISA", BusKind.Isa, own);

            List<IBusActivitySource> first = BusActivitySources.ForMachine(machine);
            List<IBusActivitySource> second = BusActivitySources.ForMachine(machine);

            Assert.That(first.Count, Is.EqualTo(2));
            Assert.That(first[1], Is.SameAs(own));
            Assert.That(second[1], Is.SameAs(own));
        }

        [Test]
        public void TheMemorySourceIsSizedFromTheCpuAddressMask()
        {
            BusyMachine machine = new BusyMachine();
            List<IBusActivitySource> sources = BusActivitySources.ForMachine(machine);
            Assert.That(sources[0].Extent, Is.EqualTo((ulong)machine.Cpu.AddressMask + 1));
        }
    }
}
