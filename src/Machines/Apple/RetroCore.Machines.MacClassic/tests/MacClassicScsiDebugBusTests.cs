//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// The machine lists its SCSI bus with the bus debug registry (bus tracing design, phase 0
    /// item 1), so the bus activity window, the bus.* commands and the MCP can watch it. Before,
    /// only the Sun-3 listed its SCSI bus.
    /// </summary>
    [TestFixture]
    public class MacClassicScsiDebugBusTests
    {
        [TestCase("Plus")]
        [TestCase("SE")]
        public void ModelWithScsi_ListsItsScsiBus(string model)
        {
            MacClassicMachine machine = new MacClassicMachine(model);

            List<DebugBusEntry> scsi = ScsiEntries(machine);
            Assert.That(machine.ScsiBus, Is.Not.Null, "test setup: this model has SCSI");
            Assert.That(scsi.Count, Is.EqualTo(1));
            Assert.That(scsi[0].Name, Is.EqualTo("SCSI"));
            Assert.That(scsi[0].Bus, Is.SameAs(machine.ScsiBus));
        }

        [TestCase("128")]
        [TestCase("512")]
        public void ModelWithoutScsi_ListsNone(string model)
        {
            MacClassicMachine machine = new MacClassicMachine(model);

            Assert.That(machine.ScsiBus, Is.Null, "test setup: this model has no SCSI");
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
