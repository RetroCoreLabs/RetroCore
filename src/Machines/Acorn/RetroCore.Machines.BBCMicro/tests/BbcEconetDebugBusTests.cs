//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Buses.Econet;
using RetroCore.Buses.Econet.Aun;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// The BBC lists its own Econet bus with the bus debug registry (bus tracing design, phase 0
    /// item 2): the bus its station is on, whoever built the link - its own <c>econet-*</c>
    /// options or a host - and nothing once the link is gone. Before, only the Avalonia app listed
    /// a bus, and only for a link the app built.
    /// </summary>
    [TestFixture]
    public class BbcEconetDebugBusTests
    {
        [Test]
        public void NoLink_ListsNoEconetBus()
        {
            BBCMicroMachine m = new BBCMicroMachine("b");

            Assert.That(EconetEntries(m).Count, Is.EqualTo(0));
        }

        [Test]
        public void EconetOptions_ListTheMachinesOwnBus_AndTurningItOffRemovesIt()
        {
            BBCMicroMachine m = new BBCMicroMachine("b");
            try
            {
                m.ConfigureFromArgs(new[] { "--econet-host=127.0.0.1", "--econet-station=42" });

                List<DebugBusEntry> on = EconetEntries(m);
                Assert.That(on.Count, Is.EqualTo(1));
                Assert.That(on[0].Name, Is.EqualTo("Econet"));
                Assert.That(on[0].Bus, Is.InstanceOf<EconetBus>());
                Assert.That(on[0].Trace, Is.InstanceOf<EconetBusActivitySource>(), "the bus hands its trace to the registry");
            }
            finally
            {
                m.ConfigureFromArgs(new[] { "--econet-host=" });   // tear the link + its socket down
            }

            Assert.That(EconetEntries(m).Count, Is.EqualTo(0));
        }

        [Test]
        public void ReconfiguringTheLink_KeepsOneEntry_ForTheNewBus()
        {
            BBCMicroMachine m = new BBCMicroMachine("b");
            try
            {
                m.ConfigureFromArgs(new[] { "--econet-host=127.0.0.1", "--econet-station=42" });
                object first = EconetEntries(m)[0].Bus;
                m.ConfigureFromArgs(new[] { "--econet-host=127.0.0.1", "--econet-station=43" });

                List<DebugBusEntry> entries = EconetEntries(m);
                Assert.That(entries.Count, Is.EqualTo(1));
                Assert.That(entries[0].Bus, Is.Not.SameAs(first));
            }
            finally
            {
                m.ConfigureFromArgs(new[] { "--econet-host=" });
            }
        }

        [Test]
        public void HostBuiltLink_IsListedByTheMachine_AndDropsOffWhenDisposed()
        {
            // The Avalonia app builds its own link on the machine's station; the machine, not the
            // app, puts that bus on the list.
            BBCMicroMachine m = new BBCMicroMachine("b");
            EconetUdpLink link = new EconetUdpLink(m.EconetStation, 0, EconetWireFormat.Aun);
            try
            {
                List<DebugBusEntry> entries = EconetEntries(m);
                Assert.That(entries.Count, Is.EqualTo(1));
                Assert.That(entries[0].Bus, Is.SameAs(link.Bus));
            }
            finally
            {
                link.Dispose();
            }

            Assert.That(EconetEntries(m).Count, Is.EqualTo(0));
        }

        private static List<DebugBusEntry> EconetEntries(BBCMicroMachine m)
        {
            List<DebugBusEntry> result = new List<DebugBusEntry>();
            IReadOnlyList<DebugBusEntry> buses = m.DebugBuses.Buses;
            for (int i = 0; i < buses.Count; i++)
            {
                if (buses[i].Kind == BusKind.Econet)
                {
                    result.Add(buses[i]);
                }
            }
            return result;
        }
    }
}
