//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Buses.Isa;
using RetroCore.Devices.Isa;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The NE2000 defaults Ronny decided on 2026-11-16: the card's own factory settings (300h,
    /// IRQ 3), the PC/AT's default card list that fits it on IRQ 2, and the station address,
    /// Novell's prefix 00:00:1B and three random bytes made once per machine and kept with it.
    /// </summary>
    [TestFixture]
    public class PcAtNe2000DefaultsTests
    {
        /// <summary>
        /// The machine's default list sets IRQ 2 where the machine needs it; a card the user puts
        /// in a slot with no jumpers named has the card's factory setting, IRQ 3; and the machine
        /// default for the jumper is IRQ 2, from the default list.
        /// </summary>
        [Test]
        public void CardPutInWithoutJumpers_HasTheFactoryIrq3_AndTheMachineDefaultIsIrq2()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.ConfigureFromArgs(new[] { "--isa2=empty", "--isa3=ne2000" });
            IsaJumperSettings settings = machine.Isa.SettingsIn(3)!;
            IsaCardSetup defaults = machine.DefaultCardSetup();
            IsaCardInfo info = machine.CardCatalogue.Find("ne2000")!;
            string machineIrq = IsaCardSetup.MachineDefaultJumper(defaults, machine.CardCatalogue, 3, "ne2000", FindJumper(info, Ne2000Card.IrqJumper));
            string machineIo = IsaCardSetup.MachineDefaultJumper(defaults, machine.CardCatalogue, 3, "ne2000", FindJumper(info, Ne2000Card.IoJumper));
            machine.Dispose();

            Assert.That(settings.Get(Ne2000Card.IrqJumper), Is.EqualTo("3"), "the card's factory setting");
            Assert.That(settings.Get(Ne2000Card.IoJumper), Is.EqualTo("300"));
            Assert.That(machineIrq, Is.EqualTo("2"), "the machine's default list fits it on IRQ 2");
            Assert.That(machineIo, Is.EqualTo("300"), "the default list keeps the factory I/O base");
        }

        /// <summary>
        /// The default station address is Novell's prefix and three more bytes; a second NE2000
        /// gets an address of its own; two machines get different addresses.
        /// </summary>
        [Test]
        public void DefaultStationAddress_IsNovellsPrefix_AndEachCardHasItsOwn()
        {
            PcAt286Machine first = new PcAt286Machine();
            first.ConfigureFromArgs(new[] { "--isa4=ne2000,io=320,irq=5" });
            byte[] one = first.Ne2000.StationAddress;
            Ne2000Card? second = first.Isa.CardIn(4) as Ne2000Card;
            byte[] two = second == null ? Array.Empty<byte>() : second.StationAddress;
            first.Dispose();
            PcAt286Machine other = new PcAt286Machine();
            byte[] otherOne = other.Ne2000.StationAddress;
            other.Dispose();

            Assert.That(second, Is.Not.Null, "slot 4 holds a second NE2000");
            Assert.That(new[] { one[0], one[1], one[2] }, Is.EqualTo(new byte[] { 0x00, 0x00, 0x1B }));
            Assert.That(new[] { two[0], two[1], two[2] }, Is.EqualTo(new byte[] { 0x00, 0x00, 0x1B }));
            Assert.That(two, Is.Not.EqualTo(one), "the second card has its own random bytes");
            // Three random bytes: the two machines share an address once in 16.7 million runs.
            Assert.That(otherOne, Is.Not.EqualTo(one), "another machine made its own address");
        }

        /// <summary>
        /// The addresses are kept with the machine: a machine built again over the same home
        /// folder has the same address as the first.
        /// </summary>
        [Test]
        public void StationAddress_IsKept_SoTheNextRunOfTheMachineHasTheSameOne()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pcat-ne2000-" + Guid.NewGuid().ToString("N"));
            try
            {
                PcAt286Machine first = new PcAt286Machine();
                first.NvramDirectoryOverride = dir;
                byte[] made = first.Ne2000.StationAddress;
                int saved = first.SaveNonVolatileMemory();
                first.Dispose();

                PcAt286Machine again = new PcAt286Machine();
                byte[] before = again.Ne2000.StationAddress;
                again.NvramDirectoryOverride = dir;
                again.LoadNonVolatileMemory();
                byte[] after = again.Ne2000.StationAddress;
                again.Dispose();

                Assert.That(saved, Is.GreaterThanOrEqualTo(1), "a new table is saved");
                Assert.That(File.Exists(Path.Combine(dir, "ne2000-mac-pcat286.bin")), Is.True);
                Assert.That(before, Is.Not.EqualTo(made), "a machine with nothing saved makes new bytes");
                Assert.That(after, Is.EqualTo(made), "the saved address comes back on the card in the slot");
            }
            finally
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, true);
                }
            }
        }

        /// <summary>
        /// The ne2000-mac setting still overrides the address; the machine says which address a
        /// card has, or will have, in plain words.
        /// </summary>
        [Test]
        public void CustomMac_Overrides_AndCardDetailsShowTheAddress()
        {
            PcAt286Machine machine = new PcAt286Machine();
            IsaCardSetup planned = machine.CurrentCardSetup();
            planned.SetCard(4, "ne2000");
            string defaultText = machine.CardDetails(planned, 2);
            string plannedText = machine.CardDetails(planned, 4);
            string serialText = machine.CardDetails(planned, 1);
            string address = Ne2000StationAddresses.Format(machine.Ne2000.StationAddress);
            machine.ConfigureFromArgs(new[] { "--ne2000-mac=custom:00:00:D8:01:02:03" });
            byte[] custom = machine.Ne2000.StationAddress;
            string customText = machine.CardDetails(machine.CurrentCardSetup(), 2);
            machine.Dispose();

            Assert.That(defaultText, Does.StartWith("Station address " + address + ": Novell's prefix 00:00:1B"));
            Assert.That(plannedText, Does.StartWith("Station address 00:00:1B:"));
            Assert.That(plannedText, Does.Not.Contain(address), "a planned second card is told its own address");
            Assert.That(serialText, Is.EqualTo(""), "a serial card has nothing to add");
            Assert.That(custom, Is.EqualTo(new byte[] { 0x00, 0x00, 0xD8, 0x01, 0x02, 0x03 }));
            Assert.That(customText, Is.EqualTo("Station address 00:00:D8:01:02:03, set by the ne2000-mac setting."));
        }

        private static IsaJumperAttribute FindJumper(IsaCardInfo info, string name)
        {
            for (int i = 0; i < info.Jumpers.Length; i++)
            {
                if (info.Jumpers[i].Name == name) return info.Jumpers[i];
            }
            throw new InvalidOperationException("no jumper " + name);
        }
    }
}
