//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Machines.Sun2.Tests.Fixtures;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.Sun2.Tests
{
    /// <summary>
    /// The machine lists its SCSI bus with the bus debug registry (bus tracing design, phase 0
    /// item 1), so the bus activity window, the bus.* commands and the MCP can watch it. Before,
    /// only the Sun-3 listed its SCSI bus.
    /// </summary>
    [TestFixture]
    public class Sun2ScsiDebugBusTests
    {
        [Test]
        public void Sun2_120_ListsItsScsiBus()
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");

            List<DebugBusEntry> scsi = ScsiEntries(machine);
            Assert.That(machine.Scsi, Is.Not.Null, "test setup: the /120 has the Multibus SCSI board");
            Assert.That(scsi.Count, Is.EqualTo(1));
            Assert.That(scsi[0].Name, Is.EqualTo("SCSI"));
            Assert.That(scsi[0].Bus, Is.SameAs(machine.Scsi!.Bus));
        }

        [Test]
        public void Sun2_50_HasNoScsiBoard_AndListsNone()
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create("50");

            Assert.That(machine.Scsi, Is.Null, "test setup: the /50 gets no SCSI board");
            Assert.That(ScsiEntries(machine).Count, Is.EqualTo(0));
        }

        /// <summary>
        /// The registry entries of kind SCSI.
        /// </summary>
        private static List<DebugBusEntry> ScsiEntries(MachineBase machine)
        {
            List<DebugBusEntry> result = new List<DebugBusEntry>();
            IReadOnlyList<DebugBusEntry> buses = machine.DebugBuses.Buses;
            for (int i = 0; i < buses.Count; i++)
            {
                if (buses[i].Kind == BusKind.Scsi)
                {
                    result.Add(buses[i]);
                }
            }
            return result;
        }
    }
}
