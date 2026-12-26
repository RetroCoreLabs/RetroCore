//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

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
    }
}
