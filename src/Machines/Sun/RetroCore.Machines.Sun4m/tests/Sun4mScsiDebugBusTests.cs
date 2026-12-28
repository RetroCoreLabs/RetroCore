//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// The machine lists its SCSI bus with the bus debug registry (bus tracing design, phase 0
    /// item 1), so the bus activity window, the bus.* commands and the MCP can watch it. Before,
    /// only the Sun-3 listed its SCSI bus.
    /// </summary>
    [TestFixture]
    public class Sun4mScsiDebugBusTests
    {
        [Test]
        public void Sun4mMachine_ListsItsScsiBus()
        {
            Sun4mMachine machine = new Sun4mMachine("openbios");

            List<DebugBusEntry> scsi = ScsiEntries(machine);
            Assert.That(machine.EspBoard, Is.Not.Null, "test setup: the model has SCSI");
            Assert.That(scsi.Count, Is.EqualTo(1));
            Assert.That(scsi[0].Name, Is.EqualTo("SCSI"));
            Assert.That(scsi[0].Bus, Is.SameAs(machine.EspBoard!.Bus));
        }

        [Test]
        public void Lx_ListsItsScsiBus()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine();

            List<DebugBusEntry> scsi = ScsiEntries(machine);
            Assert.That(scsi.Count, Is.EqualTo(1));
            Assert.That(scsi[0].Bus, Is.SameAs(machine.EspBoard.Bus));
        }

        [Test]
        public void Ss5_ListsItsScsiBus()
        {
            Sun4mSs5Machine machine = new Sun4mSs5Machine(new byte[0x1000]);

            List<DebugBusEntry> scsi = ScsiEntries(machine);
            Assert.That(scsi.Count, Is.EqualTo(1));
            Assert.That(scsi[0].Bus, Is.SameAs(machine.EspBoard.Bus));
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
