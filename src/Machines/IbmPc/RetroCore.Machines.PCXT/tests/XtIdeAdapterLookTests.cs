//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.ATA;
using RetroCore.Devices.ATA;

namespace RetroCore.Machines.PCXT.Tests
{
    /// <summary>
    /// The ports of the XT-IDE card as the chip tools show them: a look changes nothing.
    /// </summary>
    [TestFixture]
    public class XtIdeAdapterLookTests
    {
        private const uint Base = 0x300;

        /// <summary>
        /// Looks at all ports of the card while a sector waits take no word, clear no interrupt and are not reported as
        /// reads of the guest.
        /// </summary>
        [Test]
        public void LooksAtAllPorts_ChangeNothing()
        {
            AtaBus channel = new AtaBus();
            channel.AttachDevice(new AtaHardDisk(new AtaDiskConfig(1024, 16, 4, 16, model: "TEST DISK"), deviceId: 0), 0);
            channel.Reset();
            XtIdeAdapter adapter = new XtIdeAdapter(channel, Base, "test");
            adapter.WritePort(Base + 6, 0xA0);
            adapter.WritePort(Base + 7, 0xEC); // IDENTIFY DEVICE
            channel.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));
            Assert.That(channel.Interrupt, Is.True, "a sector waits");
            int activity = 0;
            channel.OnBusActivity += (AtaRegister register, ushort value, bool isWrite) => activity++;

            byte low = adapter.PeekPort(Base);
            for (int i = 0; i < 3; i++)
            {
                for (uint port = Base; port < Base + 16; port++) adapter.PeekPort(port);
            }

            Assert.That(activity, Is.Zero, "no read of the guest was reported");
            Assert.That(channel.Interrupt, Is.True, "the interrupt still waits");
            Assert.That(adapter.ReadPort(Base), Is.EqualTo(low), "the first word is still the next");
        }
    }
}
