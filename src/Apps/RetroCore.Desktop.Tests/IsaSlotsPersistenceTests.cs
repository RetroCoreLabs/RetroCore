//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Machines.Config;
using System.Collections.Generic;
using System.IO;
using RetroCore.Machines.PCAT;
using RetroCore.Desktop.Hosting.Config;
using NUnit.Framework;
using RetroCore.Buses.Isa;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// A machine's ISA card list is saved with its settings and comes back from disk unchanged, a
    /// machine that never saved one reads as "nothing saved" (so it keeps its default cards), and
    /// the saved list gives a new machine the same cards when it starts.
    /// </summary>
    [TestFixture]
    public sealed class IsaSlotsPersistenceTests
    {
        private static readonly MachineConfigKey Folder = new MachineConfigKey("PCAT", "pcat386");

        private string _root = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "RetroCoreIsaSlotsTest_" + TestContext.CurrentContext.Test.ID);
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, true);
            }
            Directory.CreateDirectory(_root);
        }

        [TearDown]
        public void TearDown()
        {
            try
            {
                if (Directory.Exists(_root)) Directory.Delete(_root, true);
            }
            catch (IOException)
            {
                // A file still held open must not fail the test that already passed.
            }
        }

        /// <summary>
        /// The list, jumpers and port connections included, read back by a second service (which
        /// reads the file, as reopening the program does).
        /// </summary>
        [Test]
        public void TheCardList_ComesBackFromDiskUnchanged()
        {
            List<IsaSlotEntry> written = new List<IsaSlotEntry>
            {
                new IsaSlotEntry { Slot = 2, Card = "ne2000", Jumpers = new Dictionary<string, string> { ["io"] = "340", ["irq"] = "5" } },
                new IsaSlotEntry { Slot = 6, Card = "serial", Jumpers = new Dictionary<string, string> { ["port"] = "COM4" },
                    Ports = new Dictionary<string, string> { ["1"] = "tcp-client:bbs.example.org:23" } },
            };
            RetroCoreConfigService saver = new RetroCoreConfigService(_root);
            saver.Machines.SetMachineIsaSlots(Folder, written);
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            saver.Machines.SaveSetup(Folder, out _);

            List<IsaSlotEntry>? read = new RetroCoreConfigService(_root).Machines.GetMachineIsaSlots(Folder);

            Assert.That(read, Is.Not.Null);
            Assert.That(read!.Count, Is.EqualTo(2));
            Assert.That(read[0].Slot, Is.EqualTo(2));
            Assert.That(read[0].Card, Is.EqualTo("ne2000"));
            Assert.That(read[0].Jumpers, Is.EqualTo(written[0].Jumpers));
            Assert.That(read[0].Ports, Is.Null);
            Assert.That(read[1].Slot, Is.EqualTo(6));
            Assert.That(read[1].Jumpers, Is.EqualTo(written[1].Jumpers));
            Assert.That(read[1].Ports, Is.EqualTo(written[1].Ports));
        }

        /// <summary>
        /// Nothing saved reads as null, not as an empty list: an empty list means every slot
        /// empty, which is a different thing from "keep the default cards".
        /// </summary>
        [Test]
        public void NothingSaved_ReadsAsNull_AndAnEmptyListAsEmpty()
        {
            Assert.That(new RetroCoreConfigService(_root).Machines.GetMachineIsaSlots(Folder), Is.Null);

            RetroCoreConfigService saver = new RetroCoreConfigService(_root);
            saver.Machines.SetMachineIsaSlots(Folder, new List<IsaSlotEntry>());
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            saver.Machines.SaveSetup(Folder, out _);
            List<IsaSlotEntry>? read = new RetroCoreConfigService(_root).Machines.GetMachineIsaSlots(Folder);
            Assert.That(read, Is.Not.Null);
            Assert.That(read!, Is.Empty);
        }

        /// <summary>
        /// The saved list, turned into the machine's arguments the way the host does at boot,
        /// gives a new machine those cards: the NE2000 at 340h in slot 2, COM4 in slot 6 with its
        /// connection, and slot 1 empty because the list left it out.
        /// </summary>
        [Test]
        public void TheSavedList_GivesANewMachineThoseCards()
        {
            List<IsaSlotEntry> written = new List<IsaSlotEntry>
            {
                new IsaSlotEntry { Slot = 2, Card = "ne2000", Jumpers = new Dictionary<string, string> { ["io"] = "340" } },
                new IsaSlotEntry { Slot = 6, Card = "serial", Jumpers = new Dictionary<string, string> { ["port"] = "COM4" },
                    Ports = new Dictionary<string, string> { ["1"] = "none" } },
            };
            RetroCoreConfigService saver = new RetroCoreConfigService(_root);
            saver.Machines.SetMachineIsaSlots(Folder, written);
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            saver.Machines.SaveSetup(Folder, out _);
            List<IsaSlotEntry>? read = new RetroCoreConfigService(_root).Machines.GetMachineIsaSlots(Folder);

            PcAt386Machine machine = new PcAt386Machine();
            try
            {
                List<string> problems = new List<string>();
                machine.ConfigureFromArgs(IsaCardSetup.ArgsForSaved(machine, read, problems));

                Assert.That(problems, Is.Empty);
                Assert.That(machine.Isa.CardIn(1), Is.Null);
                Assert.That(machine.Isa.SlotOf(machine.Ne2000), Is.EqualTo(2));
                Assert.That(machine.Isa.SettingsIn(2)!.Get("io"), Is.EqualTo("340"));
                Assert.That(machine.Isa.SlotOf(machine.SerialCard(3)), Is.EqualTo(6), "COM4 is serial card 3");
                Assert.That(machine.SerialConnectionOf(3), Is.EqualTo("none"));
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// A list saved now carries the card list version, read back from disk, so a list with no
        /// disk card gives a new machine no disk card (Ronny's decision of 2026-11-17); nothing
        /// saved reads as version 0.
        /// </summary>
        [Test]
        public void TheSavedList_KeepsItsVersion_AndNoDiskCardStaysOut()
        {
            Assert.That(new RetroCoreConfigService(_root).Machines.GetMachineIsaSlotsVersion(Folder), Is.EqualTo(0));

            List<IsaSlotEntry> written = new List<IsaSlotEntry> { new IsaSlotEntry { Slot = 1, Card = "serial" } };
            RetroCoreConfigService saver = new RetroCoreConfigService(_root);
            saver.Machines.SetMachineIsaSlots(Folder, written);
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            saver.Machines.SaveSetup(Folder, out _);
            RetroCoreConfigService again = new RetroCoreConfigService(_root);
            List<IsaSlotEntry>? read = again.Machines.GetMachineIsaSlots(Folder);
            int version = again.Machines.GetMachineIsaSlotsVersion(Folder);

            Assert.That(version, Is.EqualTo(IsaCardSetup.CurrentListVersion));
            PcAt386Machine machine = new PcAt386Machine();
            try
            {
                List<string> problems = new List<string>();
                machine.ConfigureFromArgs(IsaCardSetup.ArgsForSaved(machine, read, version, problems));

                Assert.That(problems, Is.Empty);
                for (int slot = 2; slot <= machine.Isa.SlotCount; slot++)
                {
                    Assert.That(machine.Isa.CardIn(slot), Is.Null, "slot " + slot);
                }
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// Older settings saved before the slots became the only truth for what is fitted
        /// (serial-ports, adlib, tty2) are turned into the saved card list once, with the list
        /// version written now, and taken out of the saved settings, so they are never written
        /// again; what did not fit (COM4) is named. Other settings stay, and a second boot finds
        /// nothing more to do.
        /// </summary>
        [Test]
        public void OlderCardSettings_BecomeTheSavedCardListOnce()
        {
            RetroCoreConfigService config = new RetroCoreConfigService(_root);
            config.Machines.SetMachineOptions(Folder, new Dictionary<string, string>
            {
                ["serial-ports"] = "4",
                ["tty2"] = "tcp-server:2327",
                ["ext-ram"] = "1024",
            });
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            config.Machines.SaveSetup(Folder, out _);
            PcAt386Machine machine = new PcAt386Machine();
            try
            {
                List<string> left = new List<string>();
                Assert.That(config.Machines.TakeOldCardSettings(Folder, machine, left), Is.True);

                RetroCoreConfigService again = new RetroCoreConfigService(_root);
                Dictionary<string, string> options = again.Machines.GetMachineOptions(Folder);
                List<IsaSlotEntry>? slots = again.Machines.GetMachineIsaSlots(Folder);

                Assert.That(options.ContainsKey("serial-ports"), Is.False);
                Assert.That(options.ContainsKey("tty2"), Is.False);
                Assert.That(options["ext-ram"], Is.EqualTo("1024"));
                Assert.That(again.Machines.GetMachineIsaSlotsVersion(Folder), Is.EqualTo(IsaCardSetup.CurrentListVersion));
                Assert.That(left.Count, Is.EqualTo(1));
                Assert.That(left[0], Does.Contain("COM4 was left out"));

                IsaCardSetup setup = IsaCardSetup.FromEntries(machine, slots, again.Machines.GetMachineIsaSlotsVersion(Folder), new List<string>());
                Assert.That(setup.CardIn(4), Is.EqualTo("serial"));
                Assert.That(setup.JumperIn(4, "port"), Is.EqualTo("COM3"));
                Assert.That(setup.PortConnection(4, 1), Is.EqualTo("tcp-server:2327"));
                Assert.That(setup.CardIn(2), Is.EqualTo("ne2000"), "the default cards stay");

                Assert.That(again.Machines.TakeOldCardSettings(Folder, machine, new List<string>()), Is.False, "once");
            }
            finally
            {
                machine.Dispose();
            }
        }
    }
}
