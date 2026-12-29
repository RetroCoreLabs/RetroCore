//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Buses.NDBus;
using RetroCore.Buses.NDBus.Network;
using RetroCore.Buses.NDBus.OldFramework.Machine;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The ND-100's Ethernet cards are on the machine's list of network cards, each with its own
    /// network, so the <c>net.*</c> commands every machine has reach them (Ronny, 2026-12-29:
    /// the network belongs to the card).
    /// </summary>
    [TestFixture]
    [NonParallelizable] // the backend registry is one per process
    public sealed class ND100NetworkCardTests
    {
        private static readonly byte[] Broadcast =
        {
            0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x08, 0x00, 0x26, 0x01, 0x02, 0x03, 0x08, 0x06,
        };

        [Test]
        public void BothKindsOfCard_AreListed_EachWithItsOwnNetwork()
        {
            ND100Machine machine = new ND100Machine(MachineEnvironment.Test);
            SetUpScriptRunner run = new SetUpScriptRunner(machine);
            Assert.That(machine.Ethernet.Cards.Count, Is.EqualTo(0));

            run.RunText("device.add ETH 0\ndevice.add ETHHLE 1");

            Assert.That(run.Errors, Is.Empty);
            Assert.That(machine.Ethernet.Cards.Count, Is.EqualTo(2));
            Assert.That(machine.Ethernet.Cards[0].Name, Is.EqualTo("ethernet0"));
            Assert.That(machine.Ethernet.Cards[1].Name, Is.EqualTo("ethernet1"));

            FakeEthernetBackend first = new FakeEthernetBackend();
            FakeEthernetBackend second = new FakeEthernetBackend();
            machine.Ethernet.Cards[0].SetBackend(first, "nat");
            machine.Ethernet.Cards[1].SetBackend(second, "hub:3094");
            NDBusEthernetII firmwareCard = (NDBusEthernetII)machine.GetController("ethernet0");
            NDBusEthernetIIShared otherCard = (NDBusEthernetIIShared)machine.GetController("ethernet1");

            // What net.* puts on the connection is what the card itself uses.
            Assert.That(firmwareCard.NetworkDescription, Does.StartWith("nat ("));
            Assert.That(otherCard.NetworkDescription, Does.StartWith("hub:3094 ("));

            // The host does not fetch frames for a card that does it by its own clock.
            second.Inject(Broadcast, Broadcast.Length);
            machine.Ethernet.Poll();
            Assert.That(second.Waiting, Is.EqualTo(1));
            for (int i = 0; i < LanceHostLink.PollIntervalClocks; i++)
            {
                otherCard.Clock();
            }
            Assert.That(second.Waiting, Is.EqualTo(0), "the card did not fetch the frame");
            Assert.That(machine.Ethernet.Cards[1].RxFrames, Is.EqualTo(1));
            Assert.That(machine.Ethernet.Cards[0].RxFrames, Is.EqualTo(0));
        }

        [Test]
        public void ANetworkChosenBeforeTheCard_GoesToTheCard()
        {
            ND100Machine machine = new ND100Machine(MachineEnvironment.Test);
            FakeEthernetBackend backend = new FakeEthernetBackend();
            machine.Ethernet.SetBackend(backend, "nat");

            new SetUpScriptRunner(machine).RunText("device.add ETH 0");

            Assert.That(((NDBusEthernetII)machine.GetController("ethernet0")).NetworkDescription, Does.StartWith("nat ("));
        }
    }
}
