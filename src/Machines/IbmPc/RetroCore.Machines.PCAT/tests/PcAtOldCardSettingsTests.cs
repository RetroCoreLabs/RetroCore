//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Machines;
using NUnit.Framework;
using RetroCore.Buses.Isa;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The slots are the model (Ronny's decision of 2026-11-18): the card in each slot is the only
    /// truth for what is fitted. The older settings that put cards in or out (serial-ports, adlib,
    /// ne2000, ne2000-io, ne2000-irq) are no machine options any more; old saved values and old
    /// .ini lines become cards in free slots, and what does not fit is left out and named.
    /// </summary>
    [TestFixture]
    public class PcAtOldCardSettingsTests
    {
        /// <summary>
        /// The older card settings are not machine options any more, so no window or help offers
        /// them; tty0 stays, as it puts no card in or out.
        /// </summary>
        [Test]
        public void TheOlderCardSettings_AreNoMachineOptions()
        {
            IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(typeof(PcAt386Machine));
            List<string> names = new List<string>(options.Count);
            for (int i = 0; i < options.Count; i++)
            {
                names.Add(options[i].Name);
            }
            Assert.That(names, Does.Not.Contain("serial-ports"));
            Assert.That(names, Does.Not.Contain("adlib"));
            Assert.That(names, Does.Not.Contain("ne2000"));
            Assert.That(names, Does.Not.Contain("ne2000-io"));
            Assert.That(names, Does.Not.Contain("ne2000-irq"));
            Assert.That(names, Does.Contain("tty0"));
            Assert.That(names, Does.Contain("ne2000-mac"), "the station address is no jumper and stays a setting");
        }

        /// <summary>
        /// The default cards have the NE2000 and leave at least one slot empty, and that slot is a
        /// 16-bit one, so a second network card (or any 16-bit card) fits.
        /// </summary>
        [Test]
        public void TheDefaultCards_HaveTheNe2000_AndLeaveA16BitSlotEmpty()
        {
            PcAt286Machine machine = new PcAt286Machine();
            IsaCardSetup defaults = machine.DefaultCardSetup();
            IsaCardInfo ne2000 = machine.CardCatalogue.Find("ne2000")!;
            machine.Dispose();

            Assert.That(defaults.FindCard("ne2000", null, null, machine.CardCatalogue), Is.Not.EqualTo(0));
            int empty16 = 0;
            for (int s = 1; s <= defaults.SlotCount; s++)
            {
                if (defaults.IsEmpty(s) && defaults.SlotWidth(s) == IsaSlotWidth.Bits16)
                {
                    empty16++;
                }
            }
            Assert.That(empty16, Is.GreaterThanOrEqualTo(1));
            Assert.That(defaults.FindFreeSlot(ne2000), Is.Not.EqualTo(0), "a second NE2000 has a slot");
        }

        /// <summary>
        /// serial-ports=4 on the default cards: COM3 goes in the one free slot (4), and COM4, which
        /// finds none, is left out and named in plain words with what to do instead.
        /// </summary>
        [Test]
        public void SerialPorts4_OnTheDefaults_FitsCom3_AndNamesCom4AsLeftOut()
        {
            PcAt286Machine machine = new PcAt286Machine();
            IsaCardSetup setup = machine.DefaultCardSetup();
            List<string> left = machine.ApplyOldSettings(setup, new Dictionary<string, string> { ["serial-ports"] = "4" });
            IsaJumperSettings slot4 = setup.SettingsIn(4, machine.CardCatalogue)!;
            machine.Dispose();

            Assert.That(setup.CardIn(4), Is.EqualTo("serial"));
            Assert.That(slot4.Get("port"), Is.EqualTo("COM3"));
            Assert.That(left.Count, Is.EqualTo(1));
            Assert.That(left[0], Does.Contain("serial-ports=4").And.Contain("COM4 was left out").And.Contain("FourPort"));
        }

        /// <summary>
        /// Each older setting becomes a card list change: ne2000=false takes the NE2000 out, which
        /// frees slot 2; serial-ports=3 puts COM3 there (no 8-bit slot is free); adlib=true goes in
        /// the highest free slot (4); tty2 becomes port 1 of the COM3 card; serial-ports=1 would
        /// take COM2 out. ne2000-io with ne2000=false has no card to set.
        /// </summary>
        [Test]
        public void EveryOlderSetting_BecomesACardListChange()
        {
            PcAt286Machine machine = new PcAt286Machine();
            IsaCardSetup setup = machine.DefaultCardSetup();
            Dictionary<string, string> old = new Dictionary<string, string>
            {
                ["ne2000"] = "false",
                ["ne2000-io"] = "320",
                ["serial-ports"] = "3",
                ["adlib"] = "true",
                ["tty2"] = "tcp-server:2325",
                ["tty0"] = "terminal",
            };
            List<string> left = machine.ApplyOldSettings(setup, old);

            IsaCardSetup fewer = machine.DefaultCardSetup();
            List<string> leftFewer = machine.ApplyOldSettings(fewer, new Dictionary<string, string> { ["serial-ports"] = "1" });
            machine.Dispose();

            Assert.That(setup.CardIn(2), Is.EqualTo("serial"));
            Assert.That(setup.JumperIn(2, "port"), Is.EqualTo("COM3"));
            Assert.That(setup.PortConnection(2, 1), Is.EqualTo("tcp-server:2325"));
            Assert.That(setup.CardIn(4), Is.EqualTo("adlib"));
            Assert.That(setup.PortConnection(1, 1), Is.Null, "a terminal is the default");
            Assert.That(left, Is.Empty, "ne2000-io says nothing once ne2000=false takes the card out");

            Assert.That(fewer.IsEmpty(7), Is.True, "COM2 came out");
            Assert.That(fewer.CardIn(1), Is.EqualTo("serial"));
            Assert.That(leftFewer, Is.Empty);
        }

        /// <summary>
        /// The NE2000 settings set the first NE2000's jumpers; ne2000=true with none in the list
        /// puts one in the first free 16-bit slot on IRQ 2, the machine's default.
        /// </summary>
        [Test]
        public void Ne2000Settings_SetTheJumpers_OrPutOneInAFree16BitSlot()
        {
            PcAt286Machine machine = new PcAt286Machine();
            IsaCardSetup setup = machine.DefaultCardSetup();
            List<string> left = machine.ApplyOldSettings(setup, new Dictionary<string, string> { ["ne2000-io"] = "340h", ["ne2000-irq"] = "5" });

            IsaCardSetup none = machine.DefaultCardSetup();
            none.ClearSlot(2);
            List<string> leftNone = machine.ApplyOldSettings(none, new Dictionary<string, string> { ["ne2000"] = "TRUE" });
            IsaJumperSettings fitted = none.SettingsIn(2, machine.CardCatalogue)!;

            IsaCardSetup noCard = machine.DefaultCardSetup();
            noCard.ClearSlot(2);
            List<string> leftNoCard = machine.ApplyOldSettings(noCard, new Dictionary<string, string> { ["ne2000-irq"] = "3" });
            machine.Dispose();

            Assert.That(leftNoCard, Is.EqualTo(new[] { "The older settings ne2000-io and ne2000-irq set the NE2000's jumpers, but no NE2000 is in a slot, so they were left out." }));

            Assert.That(left, Is.Empty);
            Assert.That(setup.JumperIn(2, "io"), Is.EqualTo("340"));
            Assert.That(setup.JumperIn(2, "irq"), Is.EqualTo("5"));
            Assert.That(leftNone, Is.Empty);
            Assert.That(none.CardIn(2), Is.EqualTo("ne2000"));
            Assert.That(fitted.Get("irq"), Is.EqualTo("2"));
        }

        /// <summary>
        /// A value the machine never took is named and left out; the rest still applies.
        /// </summary>
        [Test]
        public void ABadOlderValue_IsNamedAndLeftOut()
        {
            PcAt286Machine machine = new PcAt286Machine();
            IsaCardSetup setup = machine.DefaultCardSetup();
            List<string> left = machine.ApplyOldSettings(setup, new Dictionary<string, string> { ["serial-ports"] = "9", ["adlib"] = "true" });
            machine.Dispose();

            Assert.That(left.Count, Is.EqualTo(1));
            Assert.That(left[0], Does.Contain("serial-ports=9").And.Contain("1 to 4"));
            Assert.That(setup.CardIn(4), Is.EqualTo("adlib"));
        }

        /// <summary>
        /// An old .ini line with serial-ports=4 is no longer refused: the machine fits COM3 in the
        /// free slot, has three serial ports, and says in plain words that COM4 was left out.
        /// </summary>
        [Test]
        public void AnOldIniLine_SerialPorts4_FitsWhatFits_AndSaysWhatWasLeftOut()
        {
            PcAt286Machine machine = new PcAt286Machine();
            try
            {
                machine.ConfigureFromArgs(new[] { "--serial-ports=4", "--tty2=tcp-server:2326" });
                IReadOnlyList<string> problems = machine.CardSetupProblems();
                IsaCardSetup current = machine.CurrentCardSetup();

                Assert.That(machine.SerialPortCount, Is.EqualTo(3));
                Assert.That(current.CardIn(4), Is.EqualTo("serial"));
                Assert.That(current.PortConnection(4, 1), Is.EqualTo("tcp-server:2326"), "tty2 is COM3's connection");
                Assert.That(problems.Count, Is.EqualTo(1));
                Assert.That(problems[0], Does.Contain("COM4 was left out"));
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// An old .ini line's bad value is still refused before anything changes.
        /// </summary>
        [Test]
        public void AnOldIniLine_WithABadValue_IsRefused()
        {
            PcAt286Machine machine = new PcAt286Machine();
            try
            {
                ArgumentException? ex = Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--adlib=true", "--ne2000-irq=9" }));
                Assert.That(ex!.Message, Does.Contain("ne2000-irq must be 2, 3, 4 or 5"));
                Assert.That(machine.Isa.CardIn(4), Is.Null, "nothing changed");
            }
            finally
            {
                machine.Dispose();
            }
        }
    }
}
