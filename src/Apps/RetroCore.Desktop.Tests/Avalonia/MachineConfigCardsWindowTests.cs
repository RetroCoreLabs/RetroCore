//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.PCAT;
using RetroCore.Desktop.Controls;
using NUnit.Framework;
using RetroCore.Buses.Isa;
using RetroCore.Devices.Isa;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The Cards and Serial ports sections of the machine configuration window, opened on a real
    /// PC/AT 386 (ISA design, phase 2): one dropdown per slot with every card, the jumpers as
    /// dropdowns of their real choices with the default setting picked and hex shown as hex, the
    /// clash warnings in plain words, the serial ports of the cards appearing by themselves with
    /// their connection choices, the .ini line, and what the window saves.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class MachineConfigCardsWindowTests
    {
        private const string Serial = "Serial port (NS16450)";

        /// <summary>
        /// A new machine opens with COM1 in slot 1, the NE2000 in slot 2 on IRQ 2 with its station
        /// address shown, the parallel printer card in slot 3, and COM2 in slot 7, every other slot
        /// empty (Ronny's default card set of 2026-11-16; until then slot 2 was empty and this test
        /// said so, and later that day the parallel printer card was added in slot 3);
        /// every slot offers every card, a 16-bit card in an 8-bit slot says it does not fit; the
        /// older serial and network settings are not shown; both serial ports are listed; and the
        /// .ini line names the cards.
        /// </summary>
        [AvaloniaTest]
        public void NewMachine_ShowsItsCards_ItsSerialPorts_AndTheIniLine()
        {
            PcAt386Machine machine = new PcAt386Machine();
            MachineConfigWindow window = Open(machine, null, null);
            try
            {
                List<Control> found = Controls(window);

                Assert.That(CardIn(found, 1), Is.EqualTo("serial"));
                Assert.That(CardIn(found, 7), Is.EqualTo("serial"));
                Assert.That(CardIn(found, 2), Is.EqualTo("ne2000"));
                Assert.That(Value(Find<ComboBox>(found, "isa-slot2-irq")), Is.EqualTo("2"), "the machine's default");
                Assert.That(Find<TextBlock>(found, "isa-slot2-details").Text,
                    Does.StartWith("Station address " + Ne2000StationAddresses.Format(machine.Ne2000.StationAddress) + ": Novell's prefix 00:00:1B"));
                Assert.That(CardIn(found, 3), Is.EqualTo("parallel"));
                // Slots 6 and 8: the hard disk and floppy controllers, cards since 2026-11-17.
                Assert.That(CardIn(found, 4), Is.EqualTo(""), "slot 4 is empty");
                // Slot 5: the video card, a card since 2026-11-18.
                Assert.That(CardIn(found, 5), Is.EqualTo("vga"));
                Assert.That(Find<TextBlock>(found, "isa-slot5-details").Text, Does.StartWith("Video BIOS: the machine's vgabios ROM"), "the card names its BIOS");
                Assert.That(CardIn(found, 6), Is.EqualTo("atdisk"));
                Assert.That(CardIn(found, 8), Is.EqualTo("ide2"));
                Assert.That(Value(Find<ComboBox>(found, "isa-slot1-port")), Is.EqualTo("COM1"));
                Assert.That(Value(Find<ComboBox>(found, "isa-slot7-port")), Is.EqualTo("COM2"));

                // Slot 1 is 8-bit; it still offers the 16-bit NE2000 (decision D4) and says why
                // it does not fit.
                ComboBox slot1 = Find<ComboBox>(found, "isa-slot1-card");
                Assert.That(Item(slot1, 0).Label, Is.EqualTo("(empty)"));
                OptionChoiceCombo.OptionChoice ne2000 = ItemOf(slot1, "ne2000");
                Assert.That(ne2000.Label, Is.EqualTo("NE2000 network card (DP8390)"));
                Assert.That(ne2000.Description, Is.EqualTo("16-bit card, which does not fit an 8-bit slot."));
                Assert.That(ItemOf(Find<ComboBox>(found, "isa-slot2-card"), "ne2000").Description, Is.EqualTo("16-bit card."));

                Assert.That(Has(found, "option-tty0"), Is.False, "the card list sets the serial ports");
                Assert.That(Has(found, "option-serial-ports"), Is.False);
                Assert.That(Has(found, "option-ne2000"), Is.False, "the card list sets the network card");

                Assert.That(Value(Find<ComboBox>(found, "isa-slot1-port1")), Is.EqualTo("terminal"));
                Assert.That(Value(Find<ComboBox>(found, "isa-slot7-port1")), Is.EqualTo("terminal"));
                Assert.That(Find<TextBlock>(found, "isa-slot1-port1-title").Text, Is.EqualTo("COM1 — slot 1, " + Serial + ", serial port 1"));
                Assert.That(Find<TextBlock>(found, "isa-slot7-port1-title").Text, Is.EqualTo("COM2 — slot 7, " + Serial + ", serial port 1"));

                Assert.That(IniLine(found), Is.EqualTo(
                    "machine.start pcat386 --args \"--isa-list=4 --isa1=serial --isa2=ne2000,irq=2 --isa3=parallel --isa4=empty --isa5=vga --isa6=atdisk --isa7=serial,port=COM2 --isa8=ide2\""));
                Assert.That(Find<TextBlock>(found, "isa-slot1-warning").IsVisible, Is.False, "nothing to warn about");
            }
            finally
            {
                window.Close();
                machine.Dispose();
            }
        }

        /// <summary>
        /// Picking the NE2000 for slot 3 shows its jumpers as dropdowns: the I/O base in hex
        /// (300h...) with the card's factory setting picked and marked, and the IRQ at the card's
        /// factory setting, IRQ 3, with the machine's default, IRQ 2, marked as such; a changed
        /// jumper shows in the .ini line and is saved, a factory one is not.
        /// </summary>
        /// <remarks>
        /// Changed 2026-11-16 by Ronny's decision on the defaults: until then the card's IRQ
        /// default was 2 and the dropdown marked one "Default setting."; slot 3 instead of slot 2
        /// because the default card set now has an NE2000 in slot 2.
        /// </remarks>
        [AvaloniaTest]
        public void PickingTheNe2000_ShowsItsJumpers_HexWithTheFactorySetting_AndSavesThem()
        {
            PcAt386Machine machine = new PcAt386Machine();
            Dictionary<string, string>? values = null;
            List<IsaSlotEntry>? cards = null;
            MachineConfigWindow window = Open(machine, null, (v, c) =>
            {
                values = v;
                cards = c;
            });
            try
            {
                Pick(Find<ComboBox>(Controls(window), "isa-slot3-card"), "ne2000");
                List<Control> found = Controls(window);

                ComboBox io = Find<ComboBox>(found, "isa-slot3-io");
                // The card's own words for each choice, the port range in hex.
                Assert.That(Labels(io), Is.EqualTo(new[] { "300h-31Fh (factory setting)", "320h-33Fh", "340h-35Fh", "360h-37Fh" }));
                Assert.That(Value(io), Is.EqualTo("300"), "the factory setting is picked");
                Assert.That(Item(io, 0).Description, Is.EqualTo("Factory setting, and this machine's default."));
                Assert.That(Item(io, 1).Description, Is.EqualTo(""));
                ComboBox irq = Find<ComboBox>(found, "isa-slot3-irq");
                Assert.That(Labels(irq), Is.EqualTo(new[] { "IRQ 2, which is IRQ 9 on an AT", "IRQ 3 (factory setting; COM2 uses it)", "IRQ 4 (COM1 uses it)", "IRQ 5" }));
                Assert.That(Value(irq), Is.EqualTo("3"), "the card's factory setting");
                Assert.That(Item(irq, 0).Description, Is.EqualTo("This machine's default."));
                Assert.That(Item(irq, 1).Description, Is.EqualTo("Factory setting."));
                Assert.That(IniLine(found), Does.Contain("--isa3=ne2000 "), "factory jumpers are not written");

                Pick(io, "320");
                found = Controls(window);
                Assert.That(Value(Find<ComboBox>(found, "isa-slot3-io")), Is.EqualTo("320"));
                Assert.That(IniLine(found), Does.Contain("--isa3=ne2000,io=320 "));

                Click(found, "Save + reboot");
                Assert.That(cards, Is.Not.Null, "the window saved");
                IsaSlotEntry slot3 = EntryFor(cards!, 3);
                Assert.That(slot3.Card, Is.EqualTo("ne2000"));
                Assert.That(slot3.Jumpers, Is.EqualTo(new Dictionary<string, string> { ["io"] = "320" }), "only the changed jumper");
                Assert.That(values!.ContainsKey("tty0"), Is.False, "older settings the list replaces are not saved");
            }
            finally
            {
                window.Close();
                machine.Dispose();
            }
        }

        /// <summary>
        /// A second serial card on COM1 is let in, and both slots say in plain words that they use
        /// the same ports and interrupt; its serial port appears in the list. Moving its jumper to
        /// COM3 leaves only the shared interrupt and renames the port. A 16-bit card in an 8-bit
        /// slot is warned about too,
        /// and none of this stops a save.
        /// </summary>
        [AvaloniaTest]
        public void Clashes_AreWarnedAboutInPlainWords_AndTheSerialPortsFollowTheCards()
        {
            PcAt386Machine machine = new PcAt386Machine();
            List<IsaSlotEntry>? cards = null;
            MachineConfigWindow window = Open(machine, null, (_, c) => cards = c);
            try
            {
                Pick(Find<ComboBox>(Controls(window), "isa-slot2-card"), "serial");
                List<Control> found = Controls(window);
                string clash = "Slot 1 (" + Serial + ") and slot 2 (" + Serial + ") both use I/O ports 3F8h-3FFh.\n"
                    + "Slot 1 (" + Serial + ") and slot 2 (" + Serial + ") both use IRQ 4.";
                TextBlock slot2Warning = Find<TextBlock>(found, "isa-slot2-warning");
                Assert.That(slot2Warning.Text, Is.EqualTo(clash));
                Assert.That(slot2Warning.IsVisible, Is.True);
                Assert.That(Find<TextBlock>(found, "isa-slot1-warning").Text, Is.EqualTo(clash), "both slots say it");
                Assert.That(Find<TextBlock>(found, "isa-slot2-port1-title").Text, Is.EqualTo("COM1 — slot 2, " + Serial + ", serial port 1"));

                Pick(Find<ComboBox>(found, "isa-slot2-port"), "COM3");
                found = Controls(window);
                // COM3 has its own ports but shares IRQ 4 with COM1, as on a real PC.
                Assert.That(Find<TextBlock>(found, "isa-slot2-warning").Text, Is.EqualTo(
                    "Slot 1 (" + Serial + ") and slot 2 (" + Serial + ") both use IRQ 4."), "the port clash is gone");
                Assert.That(Find<TextBlock>(found, "isa-slot2-port1-title").Text, Is.EqualTo("COM3 — slot 2, " + Serial + ", serial port 1"));

                Pick(Find<ComboBox>(found, "isa-slot3-card"), "ne2000");
                Pick(Find<ComboBox>(Controls(window), "isa-slot1-card"), "ne2000");
                found = Controls(window);
                Assert.That(Find<TextBlock>(found, "isa-slot1-warning").Text, Is.EqualTo(
                    "Slot 1 is an 8-bit slot and the NE2000 network card (DP8390) is a 16-bit card. A 16-bit card in an 8-bit slot is not emulated, so the machine leaves the slot empty."));
                Assert.That(Has(found, "isa-slot1-port1"), Is.False, "the NE2000 has no serial port");
                Assert.That(Find<TextBlock>(found, "isa-slot3-warning").IsVisible, Is.False,
                    "the card in slot 1 is left out, so nothing clashes with the one in slot 3");

                Click(found, "Save + reboot");
                Assert.That(cards, Is.Not.Null, "a list with warnings is still saved");
                Assert.That(EntryFor(cards!, 1).Card, Is.EqualTo("ne2000"));
            }
            finally
            {
                window.Close();
                machine.Dispose();
            }
        }

        /// <summary>
        /// A serial port's connection is picked from the machine's own choices; a telnet server
        /// on 2323 shows in the .ini line, survives changing another slot, and is saved with its
        /// slot. A telnet server with no port number is not saved.
        /// </summary>
        [AvaloniaTest]
        public void ASerialPortConnection_IsKeptWithItsSlot_AndSaved()
        {
            PcAt386Machine machine = new PcAt386Machine();
            List<IsaSlotEntry>? cards = null;
            MachineConfigWindow window = Open(machine, null, (_, c) => cards = c);
            try
            {
                List<Control> found = Controls(window);
                Pick(Find<ComboBox>(found, "isa-slot7-port1"), "tcp-server");
                NumericUpDown port = Find<NumericUpDown>(found, "isa-slot7-port1-tcp-server-port");

                Click(found, "Save + reboot");
                Assert.That(cards, Is.Null, "a telnet server with no port number is not saved");

                port.Value = 2323;
                Assert.That(IniLine(found), Does.Contain("--isa7.port1=tcp-server:2323"));

                // Another slot changes: the window is drawn again and the port keeps its setting.
                Pick(Find<ComboBox>(found, "isa-slot4-card"), "ne2000");
                found = Controls(window);
                Assert.That(Value(Find<ComboBox>(found, "isa-slot7-port1")), Is.EqualTo("tcp-server"));
                Assert.That(Find<NumericUpDown>(found, "isa-slot7-port1-tcp-server-port").Value, Is.EqualTo(2323m));

                Click(found, "Save + reboot");
                Assert.That(cards, Is.Not.Null);
                Assert.That(EntryFor(cards!, 7).Ports, Is.EqualTo(new Dictionary<string, string> { ["1"] = "tcp-server:2323" }));
                Assert.That(EntryFor(cards!, 1).Ports, Is.Null, "a port left on its terminal is not saved");
            }
            finally
            {
                window.Close();
                machine.Dispose();
            }
        }

        /// <summary>
        /// Decision D5: a serial port's connection belongs to the card. The COM2 card is moved
        /// from slot 7 to slot 5 with the slot dropdowns, once taken out first and once put in
        /// first, and each time its telnet server on 2323 and its COM2 jumper go with it, the
        /// .ini line and the saved list name slot 5, and slot 7 is empty.
        /// </summary>
        /// <param name="putInFirst">
        /// True to fit the card in slot 5 before emptying slot 7.
        /// </param>
        [AvaloniaTest]
        [TestCase(false)]
        [TestCase(true)]
        public void MovingASerialCard_TakesItsPortConnectionAlong(bool putInFirst)
        {
            PcAt386Machine machine = new PcAt386Machine();
            List<IsaSlotEntry>? cards = null;
            MachineConfigWindow window = Open(machine, null, (_, c) => cards = c);
            try
            {
                List<Control> found = Controls(window);
                Pick(Find<ComboBox>(found, "isa-slot7-port1"), "tcp-server");
                Find<NumericUpDown>(found, "isa-slot7-port1-tcp-server-port").Value = 2323;

                if (putInFirst)
                {
                    Pick(Find<ComboBox>(found, "isa-slot5-card"), "serial");
                    Pick(Find<ComboBox>(Controls(window), "isa-slot7-card"), "");
                }
                else
                {
                    Pick(Find<ComboBox>(found, "isa-slot7-card"), "");
                    Pick(Find<ComboBox>(Controls(window), "isa-slot5-card"), "serial");
                }
                found = Controls(window);

                Assert.That(CardIn(found, 7), Is.EqualTo(""));
                Assert.That(Value(Find<ComboBox>(found, "isa-slot5-port")), Is.EqualTo("COM2"), "the card's jumper went with it");
                Assert.That(Value(Find<ComboBox>(found, "isa-slot5-port1")), Is.EqualTo("tcp-server"));
                Assert.That(Find<NumericUpDown>(found, "isa-slot5-port1-tcp-server-port").Value, Is.EqualTo(2323m));
                Assert.That(IniLine(found), Does.Contain("--isa5.port1=tcp-server:2323"));
                Assert.That(IniLine(found), Does.Not.Contain("--isa7.port1"));

                Click(found, "Save + reboot");
                Assert.That(cards, Is.Not.Null);
                Assert.That(EntryFor(cards!, 5).Ports, Is.EqualTo(new Dictionary<string, string> { ["1"] = "tcp-server:2323" }));
            }
            finally
            {
                window.Close();
                machine.Dispose();
            }
        }

        /// <summary>
        /// A saved list opens as it was saved, what it held that cannot be read is said in plain
        /// words, and Default cards puts back the cards a new machine has.
        /// </summary>
        [AvaloniaTest]
        public void ASavedList_OpensAsSaved_AndDefaultCardsPutsBackTheDefaults()
        {
            PcAt386Machine machine = new PcAt386Machine();
            List<IsaSlotEntry> saved = new List<IsaSlotEntry>
            {
                new IsaSlotEntry { Slot = 3, Card = "ne2000", Jumpers = new Dictionary<string, string> { ["irq"] = "5" } },
                new IsaSlotEntry { Slot = 5, Card = "soundblaster" },
            };
            MachineConfigWindow window = Open(machine, saved, null);
            try
            {
                List<Control> found = Controls(window);
                Assert.That(CardIn(found, 1), Is.EqualTo(""), "the saved list has no card in slot 1");
                Assert.That(CardIn(found, 3), Is.EqualTo("ne2000"));
                Assert.That(Value(Find<ComboBox>(found, "isa-slot3-irq")), Is.EqualTo("5"));
                Assert.That(Value(Find<ComboBox>(found, "isa-slot3-io")), Is.EqualTo("300"));
                Assert.That(Find<TextBlock>(found, "isa-problems").Text, Is.EqualTo(
                    "Slot 5: the saved card 'soundblaster' is not one this machine can build, so the slot is left empty."));
                Assert.That(Find<TextBlock>(found, "isa-no-ports").Text, Is.EqualTo("No card in the list has a serial port."));

                Click(found, "Default cards");
                found = Controls(window);
                Assert.That(CardIn(found, 1), Is.EqualTo("serial"));
                Assert.That(CardIn(found, 3), Is.EqualTo("parallel"), "the default parallel printer card");
                Assert.That(CardIn(found, 7), Is.EqualTo("serial"));
                Assert.That(Has(found, "isa-slot7-port1"), Is.True);
            }
            finally
            {
                window.Close();
                machine.Dispose();
            }
        }

        /// <summary>
        /// Every card in the PC/AT's catalogue is offered in every slot, the Sound Blaster 2.0 and
        /// the AST FourPort among them, each with its name and width; the 8-bit cards fit an 8-bit
        /// slot.
        /// </summary>
        [AvaloniaTest]
        public void EverySlot_OffersEveryCardInTheCatalogue()
        {
            PcAt386Machine machine = new PcAt386Machine();
            MachineConfigWindow window = Open(machine, null, null);
            try
            {
                List<Control> found = Controls(window);
                IsaCardCatalogue catalogue = machine.CardCatalogue;
                Assert.That(catalogue.Find("sb20"), Is.Not.Null, "the catalogue has the Sound Blaster");
                Assert.That(catalogue.Find("fourport"), Is.Not.Null, "the catalogue has the FourPort");
                for (int slot = 1; slot <= 8; slot++)
                {
                    ComboBox combo = Find<ComboBox>(found, "isa-slot" + slot + "-card");
                    Assert.That(combo.Items.Count, Is.EqualTo(catalogue.Count + 1), "slot " + slot + ": (empty) and every card");
                    for (int i = 0; i < catalogue.Count; i++)
                    {
                        Assert.That(ItemOf(combo, catalogue[i].Identity.Id).Label, Is.EqualTo(IsaCardSetup.CardName(catalogue[i])), "slot " + slot);
                    }
                }
                ComboBox slot1 = Find<ComboBox>(found, "isa-slot1-card");
                Assert.That(ItemOf(slot1, "sb20").Label, Is.EqualTo("Sound Blaster 2.0"));
                Assert.That(ItemOf(slot1, "sb20").Description, Is.EqualTo("8-bit card."));
                Assert.That(ItemOf(slot1, "fourport").Label, Is.EqualTo("AST FourPort (Async Cluster Adapter)"));
                Assert.That(ItemOf(slot1, "fourport").Description, Is.EqualTo("8-bit card."));
            }
            finally
            {
                window.Close();
                machine.Dispose();
            }
        }

        /// <summary>
        /// Picking the Sound Blaster 2.0 shows its two jumpers, the I/O base in hex and the
        /// interrupt, as dropdowns of the card's real choices with the factory setting picked and
        /// marked. The card has no DMA jumper: it is wired to DMA channel 1, which its description
        /// says.
        /// </summary>
        [AvaloniaTest]
        public void PickingTheSoundBlaster_ShowsItsJumpers_WithTheFactorySetting()
        {
            PcAt386Machine machine = new PcAt386Machine();
            MachineConfigWindow window = Open(machine, null, null);
            try
            {
                Pick(Find<ComboBox>(Controls(window), "isa-slot4-card"), "sb20");
                List<Control> found = Controls(window);
                Assert.That(CardIn(found, 4), Is.EqualTo("sb20"));

                ComboBox io = Find<ComboBox>(found, "isa-slot4-io");
                Assert.That(Labels(io), Is.EqualTo(new[] { "220h-22Fh (factory setting)", "240h-24Fh" }));
                Assert.That(Value(io), Is.EqualTo("220"));
                Assert.That(Item(io, 0).Description, Is.EqualTo("Factory setting, and this machine's default."));
                Assert.That(Item(io, 1).Description, Is.EqualTo(""));

                ComboBox irq = Find<ComboBox>(found, "isa-slot4-irq");
                Assert.That(Labels(irq), Is.EqualTo(new[] { "IRQ 2, which is IRQ 9 on an AT", "IRQ 3 (COM2 uses it)", "IRQ 5", "IRQ 7 (factory setting)" }));
                Assert.That(Value(irq), Is.EqualTo("7"));
                Assert.That(Item(irq, 3).Description, Is.EqualTo("Factory setting, and this machine's default."));
                Assert.That(Has(found, "isa-slot4-dma"), Is.False, "the card has no DMA jumper");
                Assert.That(machine.CardCatalogue.Find("sb20")!.Identity.Description, Does.Contain("DMA channel 1"));
                Assert.That(Has(found, "isa-slot4-port1"), Is.False, "the Sound Blaster has no serial port");
                Assert.That(IniLine(found), Does.Contain("--isa4=sb20 "));

                Pick(irq, "5");
                Assert.That(IniLine(Controls(window)), Does.Contain("--isa4=sb20,irq=5 "));
            }
            finally
            {
                window.Close();
                machine.Dispose();
            }
        }

        /// <summary>
        /// Picking the Cirrus CL-GD5428 card for slot 5 shows its display memory setting as a
        /// dropdown, 1 MB (factory setting) or 2 MB; picking 2 MB puts <c>memory=2M</c> in the
        /// .ini line.
        /// </summary>
        [AvaloniaTest]
        public void PickingTheCirrusCard_ShowsItsMemorySetting_AndTwoMegabytesGoesInTheIniLine()
        {
            PcAt386Machine machine = new PcAt386Machine();
            MachineConfigWindow window = Open(machine, null, null);
            try
            {
                Pick(Find<ComboBox>(Controls(window), "isa-slot5-card"), "gd5428");
                List<Control> found = Controls(window);
                Assert.That(CardIn(found, 5), Is.EqualTo("gd5428"));

                ComboBox memory = Find<ComboBox>(found, "isa-slot5-memory");
                Assert.That(Labels(memory), Is.EqualTo(new[] { "1 MB, one bank of DRAMs (factory setting)", "2 MB, the second bank of DRAMs fitted (BIOS 1.41 still reports 1 MB: pick BIOS 1.21 to use the second megabyte)" }));
                Assert.That(Value(memory), Is.EqualTo("1M"));
                Assert.That(IniLine(found), Does.Contain("--isa5=gd5428 "));

                Pick(memory, "2M");
                Assert.That(IniLine(Controls(window)), Does.Contain("--isa5=gd5428,memory=2M "));
            }
            finally
            {
                window.Close();
                machine.Dispose();
            }
        }

        /// <summary>
        /// With no DSP program anywhere, a picked Sound Blaster says in plain words that it is
        /// missing, the file name, where to put it and the script that builds it; with the file in
        /// the ROM folder shared by every PC model, it says the program was found.
        /// </summary>
        [AvaloniaTest]
        public void PickingTheSoundBlaster_SaysWhetherItsDspProgramIsThere()
        {
            // The real DSP program, found before the root moves; it is not shipped.
            string realRom = System.IO.Path.Combine(RetroCorePaths.GetMachinesRoot(), IsaCardRoms.SharedFolderName,
                RetroCorePaths.RomsSubfolder, "sb20", "sbv202.bin");
            using (TempRetroCoreRoot root = TempRetroCoreRoot.Create("retrocore-cards-sb20"))
            {
                string shared = System.IO.Path.Combine(RetroCorePaths.GetMachinesRoot(), IsaCardRoms.SharedFolderName, RetroCorePaths.RomsSubfolder);
                string missing = SoundBlasterDetails();
                Assert.That(missing, Does.StartWith("DSP program missing"));
                Assert.That(missing, Does.Contain("sbv202.bin"));
                Assert.That(missing, Does.Contain(shared));
                Assert.That(missing, Does.Contain("pwsh src/eng/scripts/build-sb-dsp-rom.ps1"));

                Assert.That(System.IO.File.Exists(realRom), Is.True, "this test needs the DSP program at " + realRom);
                System.IO.Directory.CreateDirectory(shared);
                System.IO.File.Copy(realRom, System.IO.Path.Combine(shared, "sbv202.bin"));
                string present = SoundBlasterDetails();
                Assert.That(present, Does.StartWith("DSP program found"));
                Assert.That(present, Does.Contain("sbv202.bin"));
            }
        }

        /// <summary>
        /// Picking the AST FourPort shows its four switches as dropdowns with the factory settings
        /// picked, and its four serial ports join the Serial ports list named as the switches put
        /// them: COM1, COM2, 2B0h and 2B8h in compatible mode, 1A0h to 1B8h in enhanced mode with
        /// the low address range.
        /// </summary>
        [AvaloniaTest]
        public void PickingTheFourPort_ShowsItsSwitches_AndAddsItsFourSerialPorts()
        {
            PcAt386Machine machine = new PcAt386Machine();
            MachineConfigWindow window = Open(machine, null, null);
            try
            {
                Pick(Find<ComboBox>(Controls(window), "isa-slot3-card"), "fourport");
                List<Control> found = Controls(window);
                Assert.That(Value(Find<ComboBox>(found, "isa-slot3-mode")), Is.EqualTo("compatible"));
                Assert.That(Value(Find<ComboBox>(found, "isa-slot3-address")), Is.EqualTo("high"));
                Assert.That(Value(Find<ComboBox>(found, "isa-slot3-irq")), Is.EqualTo("2"));
                Assert.That(Value(Find<ComboBox>(found, "isa-slot3-sharing")), Is.EqualTo("off"));
                Assert.That(Labels(Find<ComboBox>(found, "isa-slot3-mode")), Is.EqualTo(new[]
                {
                    "SW3-1 ON: channels 1 and 2 are COM1 and COM2 (factory setting)",
                    "SW3-1 OFF: all four channels share one interrupt line",
                }));
                Assert.That(Labels(Find<ComboBox>(found, "isa-slot3-irq")).Length, Is.EqualTo(6));
                string name = "AST FourPort (Async Cluster Adapter)";
                Assert.That(Find<TextBlock>(found, "isa-slot3-port1-title").Text, Is.EqualTo("COM1 — slot 3, " + name + ", serial port 1"));
                Assert.That(Find<TextBlock>(found, "isa-slot3-port2-title").Text, Is.EqualTo("COM2 — slot 3, " + name + ", serial port 2"));
                Assert.That(Find<TextBlock>(found, "isa-slot3-port3-title").Text, Is.EqualTo("2B0h — slot 3, " + name + ", serial port 3"));
                Assert.That(Find<TextBlock>(found, "isa-slot3-port4-title").Text, Is.EqualTo("2B8h — slot 3, " + name + ", serial port 4"));
                Assert.That(Find<TextBlock>(found, "isa-slot1-port1-title").Text, Does.StartWith("COM1 — slot 1"), "the serial cards keep their ports");
                Assert.That(Find<TextBlock>(found, "isa-slot3-warning").Text, Does.Contain("Slot 1 (" + Serial + ") and slot 3 (" + name + ")"),
                    "COM1 twice is warned about");

                Pick(Find<ComboBox>(found, "isa-slot3-mode"), "enhanced");
                Pick(Find<ComboBox>(Controls(window), "isa-slot3-address"), "low");
                Pick(Find<ComboBox>(Controls(window), "isa-slot3-irq"), "5");
                found = Controls(window);
                string[] names = { "1A0h", "1A8h", "1B0h", "1B8h" };
                for (int p = 1; p <= 4; p++)
                {
                    Assert.That(Find<TextBlock>(found, "isa-slot3-port" + p + "-title").Text,
                        Is.EqualTo(names[p - 1] + " — slot 3, " + name + ", serial port " + p));
                    Assert.That(Value(Find<ComboBox>(found, "isa-slot3-port" + p)), Is.EqualTo("terminal"));
                }
                Assert.That(Find<TextBlock>(found, "isa-slot3-warning").IsVisible, Is.False, "nothing clashes now");
                Assert.That(IniLine(found), Does.Contain("--isa3=fourport,mode=enhanced,address=low,irq=5 "));
            }
            finally
            {
                window.Close();
                machine.Dispose();
            }
        }

        /// <summary>
        /// A Sound Blaster on IRQ 5 at 240h and a FourPort in enhanced mode with a telnet server on
        /// its third port are saved, and a window opened on the saved list shows both cards with
        /// the same jumpers and the same connection, and saves the same list again.
        /// </summary>
        [AvaloniaTest]
        public void SoundBlasterAndFourPort_AreKeptBySaveAndReopen()
        {
            PcAt386Machine machine = new PcAt386Machine();
            List<IsaSlotEntry>? cards = null;
            MachineConfigWindow window = Open(machine, null, (_, c) => cards = c);
            try
            {
                Pick(Find<ComboBox>(Controls(window), "isa-slot4-card"), "sb20");
                Pick(Find<ComboBox>(Controls(window), "isa-slot4-io"), "240");
                Pick(Find<ComboBox>(Controls(window), "isa-slot4-irq"), "5");
                Pick(Find<ComboBox>(Controls(window), "isa-slot5-card"), "fourport");
                Pick(Find<ComboBox>(Controls(window), "isa-slot5-mode"), "enhanced");
                List<Control> found = Controls(window);
                Pick(Find<ComboBox>(found, "isa-slot5-port3"), "tcp-server");
                Find<NumericUpDown>(found, "isa-slot5-port3-tcp-server-port").Value = 2424;
                Click(found, "Save + reboot");
            }
            finally
            {
                window.Close();
            }

            try
            {
                Assert.That(cards, Is.Not.Null, "the window saved");
                IsaSlotEntry sb = EntryFor(cards!, 4);
                Assert.That(sb.Card, Is.EqualTo("sb20"));
                Assert.That(sb.Jumpers, Is.EqualTo(new Dictionary<string, string> { ["io"] = "240", ["irq"] = "5" }));
                IsaSlotEntry four = EntryFor(cards!, 5);
                Assert.That(four.Card, Is.EqualTo("fourport"));
                Assert.That(four.Jumpers, Is.EqualTo(new Dictionary<string, string> { ["mode"] = "enhanced" }));
                Assert.That(four.Ports, Is.EqualTo(new Dictionary<string, string> { ["3"] = "tcp-server:2424" }));

                List<IsaSlotEntry>? again = null;
                // Reopened with the version the host saves beside the list: the list replaced the
                // video card in slot 5, and a list without the version would get it back
                // (since 2026-11-18), with no free slot left for it.
                MachineConfigWindow reopened = Open(machine, cards, (_, c) => again = c, IsaCardSetup.CurrentListVersion);
                try
                {
                    List<Control> found = Controls(reopened);
                    Assert.That(CardIn(found, 4), Is.EqualTo("sb20"));
                    Assert.That(Value(Find<ComboBox>(found, "isa-slot4-io")), Is.EqualTo("240"));
                    Assert.That(Value(Find<ComboBox>(found, "isa-slot4-irq")), Is.EqualTo("5"));
                    Assert.That(CardIn(found, 5), Is.EqualTo("fourport"));
                    Assert.That(Value(Find<ComboBox>(found, "isa-slot5-mode")), Is.EqualTo("enhanced"));
                    Assert.That(Value(Find<ComboBox>(found, "isa-slot5-address")), Is.EqualTo("high"));
                    Assert.That(Value(Find<ComboBox>(found, "isa-slot5-port3")), Is.EqualTo("tcp-server"));
                    Assert.That(Find<NumericUpDown>(found, "isa-slot5-port3-tcp-server-port").Value, Is.EqualTo(2424m));
                    Assert.That(Value(Find<ComboBox>(found, "isa-slot5-port1")), Is.EqualTo("terminal"));
                    Assert.That(Has(found, "isa-problems"), Is.False, "the saved list reads back whole");

                    Click(found, "Save + reboot");
                    Assert.That(again, Is.Not.Null);
                    Assert.That(EntryFor(again!, 4).Jumpers, Is.EqualTo(sb.Jumpers));
                    Assert.That(EntryFor(again!, 5).Jumpers, Is.EqualTo(four.Jumpers));
                    Assert.That(EntryFor(again!, 5).Ports, Is.EqualTo(four.Ports));
                }
                finally
                {
                    reopened.Close();
                }
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// Picking the AdLib card shows it as an 8-bit card with no jumpers (it is hard-wired to
        /// 388h), no serial port and no warning; the .ini line names it; a save keeps it in its slot
        /// with no jumpers, and a window opened on the saved list shows it there again.
        /// </summary>
        [AvaloniaTest]
        public void PickingTheAdLib_ShowsNoJumpers_AndIsKeptBySaveAndReopen()
        {
            PcAt386Machine machine = new PcAt386Machine();
            List<IsaSlotEntry>? cards = null;
            MachineConfigWindow window = Open(machine, null, (_, c) => cards = c);
            try
            {
                ComboBox slot4 = Find<ComboBox>(Controls(window), "isa-slot4-card");
                Assert.That(ItemOf(slot4, "adlib").Label, Is.EqualTo("AdLib Music Synthesizer Card"));
                Assert.That(ItemOf(slot4, "adlib").Description, Is.EqualTo("8-bit card."));
                Pick(slot4, "adlib");
                List<Control> found = Controls(window);
                Assert.That(CardIn(found, 4), Is.EqualTo("adlib"));
                Assert.That(Has(found, "isa-slot4-io"), Is.False, "no I/O jumper");
                Assert.That(Has(found, "isa-slot4-irq"), Is.False, "no interrupt jumper");
                Assert.That(Has(found, "isa-slot4-port1"), Is.False, "no serial port");
                Assert.That(Find<TextBlock>(found, "isa-slot4-warning").IsVisible, Is.False, "nothing else uses 388h-389h");
                Assert.That(IniLine(found), Does.Contain("--isa4=adlib "));
                Click(found, "Save + reboot");
            }
            finally
            {
                window.Close();
            }

            try
            {
                Assert.That(cards, Is.Not.Null, "the window saved");
                IsaSlotEntry adlib = EntryFor(cards!, 4);
                Assert.That(adlib.Card, Is.EqualTo("adlib"));
                Assert.That(adlib.Jumpers, Is.Null.Or.Empty, "no jumpers saved");

                MachineConfigWindow reopened = Open(machine, cards, null);
                try
                {
                    List<Control> found = Controls(reopened);
                    Assert.That(CardIn(found, 4), Is.EqualTo("adlib"));
                    Assert.That(Has(found, "isa-problems"), Is.False, "the saved list reads back whole");
                }
                finally
                {
                    reopened.Close();
                }
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// Picking the game port card (the IBM Game Control Adapter) shows it as an 8-bit card with
        /// no jumpers (it is wired to 201h), no serial port and no warning; the .ini line names it;
        /// a save keeps it in its slot with no jumpers, and a window opened on the saved list shows
        /// it there again.
        /// </summary>
        [AvaloniaTest]
        public void PickingTheGamePort_ShowsNoJumpers_AndIsKeptBySaveAndReopen()
        {
            PcAt386Machine machine = new PcAt386Machine();
            List<IsaSlotEntry>? cards = null;
            MachineConfigWindow window = Open(machine, null, (_, c) => cards = c);
            try
            {
                ComboBox slot4 = Find<ComboBox>(Controls(window), "isa-slot4-card");
                Assert.That(ItemOf(slot4, "gameport").Label, Is.EqualTo("IBM Game Control Adapter"));
                Assert.That(ItemOf(slot4, "gameport").Description, Is.EqualTo("8-bit card."));
                Pick(slot4, "gameport");
                List<Control> found = Controls(window);
                Assert.That(CardIn(found, 4), Is.EqualTo("gameport"));
                Assert.That(Has(found, "isa-slot4-io"), Is.False, "no I/O jumper");
                Assert.That(Has(found, "isa-slot4-irq"), Is.False, "no interrupt jumper");
                Assert.That(Has(found, "isa-slot4-port1"), Is.False, "no serial port");
                Assert.That(Find<TextBlock>(found, "isa-slot4-warning").IsVisible, Is.False, "nothing else uses 201h");
                Assert.That(IniLine(found), Does.Contain("--isa4=gameport "));
                Click(found, "Save + reboot");
            }
            finally
            {
                window.Close();
            }

            try
            {
                Assert.That(cards, Is.Not.Null, "the window saved");
                IsaSlotEntry gamePort = EntryFor(cards!, 4);
                Assert.That(gamePort.Card, Is.EqualTo("gameport"));
                Assert.That(gamePort.Jumpers, Is.Null.Or.Empty, "no jumpers saved");

                MachineConfigWindow reopened = Open(machine, cards, null);
                try
                {
                    List<Control> found = Controls(reopened);
                    Assert.That(CardIn(found, 4), Is.EqualTo("gameport"));
                    Assert.That(Has(found, "isa-problems"), Is.False, "the saved list reads back whole");
                }
                finally
                {
                    reopened.Close();
                }
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// The hard disk and floppy controllers (cards since 2026-11-17): a new machine shows the
        /// IBM AT Fixed Disk and Diskette Drive Adapter in slot 6 with its two address jumpers at
        /// the primary addresses, and the second IDE channel in slot 8 with none, neither with a
        /// warning; a jumper changed in the window is saved; and a list saved before they were
        /// cards opens with both of them back.
        /// </summary>
        [AvaloniaTest]
        public void DiskCards_AreShown_SavedWithTheirJumpers_AndGivenBackToAnOlderList()
        {
            PcAt386Machine machine = new PcAt386Machine();
            List<IsaSlotEntry>? cards = null;
            MachineConfigWindow window = Open(machine, null, (_, c) => cards = c);
            try
            {
                List<Control> found = Controls(window);
                Assert.That(CardIn(found, 6), Is.EqualTo("atdisk"));
                Assert.That(ItemOf(Find<ComboBox>(found, "isa-slot6-card"), "atdisk").Label, Is.EqualTo("IBM AT Fixed Disk and Diskette Drive Adapter"));
                Assert.That(Value(Find<ComboBox>(found, "isa-slot6-disk")), Is.EqualTo("1F0"));
                Assert.That(Value(Find<ComboBox>(found, "isa-slot6-diskette")), Is.EqualTo("3F0"));
                Assert.That(Find<TextBlock>(found, "isa-slot6-warning").IsVisible, Is.False);
                Assert.That(CardIn(found, 8), Is.EqualTo("ide2"));
                Assert.That(Has(found, "isa-slot8-io"), Is.False, "no jumpers");
                Assert.That(Find<TextBlock>(found, "isa-slot8-warning").IsVisible, Is.False);

                Pick(Find<ComboBox>(found, "isa-slot6-diskette"), "370");
                found = Controls(window);
                Assert.That(IniLine(found), Does.Contain("--isa6=atdisk,diskette=370 "));
                Click(found, "Save + reboot");
            }
            finally
            {
                window.Close();
            }

            try
            {
                Assert.That(cards, Is.Not.Null, "the window saved");
                IsaSlotEntry disk = EntryFor(cards!, 6);
                Assert.That(disk.Card, Is.EqualTo("atdisk"));
                Assert.That(disk.Jumpers!["diskette"], Is.EqualTo("370"));
                Assert.That(EntryFor(cards!, 8).Card, Is.EqualTo("ide2"));

                // Saved before the controllers were cards: COM1 and COM2 only.
                List<IsaSlotEntry> older = new List<IsaSlotEntry>
                {
                    new IsaSlotEntry { Slot = 1, Card = "serial" },
                    new IsaSlotEntry { Slot = 7, Card = "serial", Jumpers = new Dictionary<string, string> { { "port", "COM2" } } },
                };
                MachineConfigWindow reopened = Open(machine, older, null);
                try
                {
                    List<Control> found = Controls(reopened);
                    Assert.That(CardIn(found, 6), Is.EqualTo("atdisk"));
                    Assert.That(CardIn(found, 8), Is.EqualTo("ide2"));
                    Assert.That(Has(found, "isa-problems"), Is.False, "the older list reads back whole");
                }
                finally
                {
                    reopened.Close();
                }
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// An AdLib card and a Sound Blaster in one list: both slots warn that they use ports
        /// 388h-389h, and the Sound Blaster's slot (the later one) says the machine leaves it empty.
        /// The Sound Blaster at its IRQ 7 also shares that interrupt with the default parallel
        /// printer card in slot 3, which its slot says too (accepted by Ronny, 2026-11-16).
        /// </summary>
        [AvaloniaTest]
        public void AdLibAndSoundBlaster_AreWarnedAbout_AndTheLaterSlotSaysItIsLeftEmpty()
        {
            PcAt386Machine machine = new PcAt386Machine();
            MachineConfigWindow window = Open(machine, null, null);
            try
            {
                Pick(Find<ComboBox>(Controls(window), "isa-slot4-card"), "adlib");
                Pick(Find<ComboBox>(Controls(window), "isa-slot5-card"), "sb20");
                List<Control> found = Controls(window);
                TextBlock warning4 = Find<TextBlock>(found, "isa-slot4-warning");
                TextBlock warning5 = Find<TextBlock>(found, "isa-slot5-warning");
                Assert.That(warning4.IsVisible, Is.True);
                Assert.That(warning4.Text, Does.Contain("388h-389h"));
                Assert.That(warning5.Text, Does.Contain(warning4.Text), "both slots say it");
                Assert.That(warning5.Text, Does.Contain("Slot 3 (IBM Parallel Printer Adapter)"), "IRQ 7 is shared with the printer card");
                Assert.That(Find<TextBlock>(found, "isa-slot5-details").Text, Does.StartWith(
                    "The AdLib Music Synthesizer Card in slot 4 already has an FM chip answering at ports 388h-389h"));
            }
            finally
            {
                window.Close();
                machine.Dispose();
            }
        }

        /// <summary>
        /// Picking the parallel printer card shows it as an 8-bit card with one jumper, J1's
        /// address (378h as the logic diagram draws it, or 278h), no interrupt jumper (it is wired
        /// to IRQ 7), no serial port and no warning; the .ini line names it and its address; a
        /// save keeps the card and its jumper, and a window opened on the saved list shows them.
        /// </summary>
        [AvaloniaTest]
        public void PickingTheParallelCard_ShowsItsAddressJumper_AndIsKeptBySaveAndReopen()
        {
            PcAt386Machine machine = new PcAt386Machine();
            List<IsaSlotEntry>? cards = null;
            MachineConfigWindow window = Open(machine, null, (_, c) => cards = c);
            try
            {
                // Since 2026-11-16 the default card set has a parallel card in slot 3; take it out so
                // this card is the only one.
                Pick(Find<ComboBox>(Controls(window), "isa-slot3-card"), "");
                ComboBox slot4 = Find<ComboBox>(Controls(window), "isa-slot4-card");
                Assert.That(ItemOf(slot4, "parallel").Label, Is.EqualTo("IBM Parallel Printer Adapter"));
                Assert.That(ItemOf(slot4, "parallel").Description, Is.EqualTo("8-bit card."));
                Pick(slot4, "parallel");
                List<Control> found = Controls(window);
                Assert.That(CardIn(found, 4), Is.EqualTo("parallel"));

                ComboBox io = Find<ComboBox>(found, "isa-slot4-io");
                Assert.That(Labels(io), Is.EqualTo(new[] { "378h-37Fh (jumper J1 fitted, as the logic diagram draws it)", "278h-27Fh (jumper J1 open)" }));
                Assert.That(Value(io), Is.EqualTo("378"));
                Assert.That(Has(found, "isa-slot4-irq"), Is.False, "no interrupt jumper: IRQ 7 is wired");
                Assert.That(Has(found, "isa-slot4-port1"), Is.False, "no serial port");
                Assert.That(Find<TextBlock>(found, "isa-slot4-warning").IsVisible, Is.False, "nothing else uses 378h or IRQ 7");
                Assert.That(IniLine(found), Does.Contain("--isa4=parallel "));

                Pick(io, "278");
                found = Controls(window);
                Assert.That(IniLine(found), Does.Contain("--isa4=parallel,io=278 "));
                Click(found, "Save + reboot");
            }
            finally
            {
                window.Close();
            }

            try
            {
                Assert.That(cards, Is.Not.Null, "the window saved");
                IsaSlotEntry parallel = EntryFor(cards!, 4);
                Assert.That(parallel.Card, Is.EqualTo("parallel"));
                Assert.That(parallel.Jumpers, Is.Not.Null);
                Assert.That(parallel.Jumpers!["io"], Is.EqualTo("278"));

                MachineConfigWindow reopened = Open(machine, cards, null);
                try
                {
                    List<Control> found = Controls(reopened);
                    Assert.That(CardIn(found, 4), Is.EqualTo("parallel"));
                    Assert.That(Value(Find<ComboBox>(found, "isa-slot4-io")), Is.EqualTo("278"));
                    Assert.That(Has(found, "isa-problems"), Is.False, "the saved list reads back whole");
                }
                finally
                {
                    reopened.Close();
                }
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// Two parallel cards, one at 378h and one at 278h, share IRQ 7 (both are wired to it):
        /// both slots warn about it, and saving is still allowed (decision D4). The first is the
        /// default card set's parallel card in slot 3 (Ronny's decision of 2026-11-16; until then
        /// this test picked both, in slots 4 and 5).
        /// </summary>
        [AvaloniaTest]
        public void TwoParallelCards_AreWarnedAboutSharingIrq7()
        {
            PcAt386Machine machine = new PcAt386Machine();
            MachineConfigWindow window = Open(machine, null, null);
            try
            {
                Pick(Find<ComboBox>(Controls(window), "isa-slot4-card"), "parallel");
                Pick(Find<ComboBox>(Controls(window), "isa-slot4-io"), "278");
                List<Control> found = Controls(window);
                TextBlock warning3 = Find<TextBlock>(found, "isa-slot3-warning");
                TextBlock warning4 = Find<TextBlock>(found, "isa-slot4-warning");
                Assert.That(warning3.IsVisible, Is.True);
                Assert.That(warning3.Text, Does.Contain("IRQ 7"));
                Assert.That(warning4.Text, Is.EqualTo(warning3.Text), "both slots say it");
                Assert.That(IniLine(found), Does.Contain("--isa3=parallel --isa4=parallel,io=278"));
            }
            finally
            {
                window.Close();
                machine.Dispose();
            }
        }

        // Opens a window on a new machine, picks the Sound Blaster for slot 4 and reads what the
        // slot says below its jumpers.
        private static string SoundBlasterDetails()
        {
            PcAt386Machine machine = new PcAt386Machine();
            MachineConfigWindow window = Open(machine, null, null);
            try
            {
                Pick(Find<ComboBox>(Controls(window), "isa-slot4-card"), "sb20");
                return Find<TextBlock>(Controls(window), "isa-slot4-details").Text ?? "";
            }
            finally
            {
                window.Close();
                machine.Dispose();
            }
        }

        private static MachineConfigWindow Open(PcAt386Machine machine, List<IsaSlotEntry>? saved, MachineConfigWindow.CardsSavedHandler? onSaved, int savedVersion = 0)
        {
            MachineConfigWindow window = new MachineConfigWindow(
                typeof(PcAt386Machine), new Dictionary<string, string>(), "PC/AT 386", "pcat386", machine, saved, onSaved, savedVersion);
            window.Show();
            return window;
        }

        private static List<Control> Controls(Window window)
        {
            List<Control> found = new List<Control>();
            LogicalTreeSearch.Collect(window, found);
            return found;
        }

        private static string CardIn(List<Control> found, int slot) => Value(Find<ComboBox>(found, "isa-slot" + slot + "-card"));

        private static string IniLine(List<Control> found) => Find<SelectableTextBlock>(found, "isa-ini-line").Text ?? "";

        private static string Value(ComboBox combo) => OptionChoiceCombo.ReadValue(combo);

        private static OptionChoiceCombo.OptionChoice Item(ComboBox combo, int index) => (OptionChoiceCombo.OptionChoice)combo.Items[index]!;

        private static OptionChoiceCombo.OptionChoice ItemOf(ComboBox combo, string value)
        {
            for (int i = 0; i < combo.Items.Count; i++)
            {
                if (Item(combo, i).Value == value)
                {
                    return Item(combo, i);
                }
            }
            Assert.Fail(combo.Name + " offers no '" + value + "'");
            return null!;
        }

        private static string[] Labels(ComboBox combo)
        {
            string[] labels = new string[combo.Items.Count];
            for (int i = 0; i < labels.Length; i++)
            {
                labels[i] = Item(combo, i).Label;
            }
            return labels;
        }

        private static void Pick(ComboBox combo, string value)
        {
            for (int i = 0; i < combo.Items.Count; i++)
            {
                if (Item(combo, i).Value == value)
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            Assert.Fail(combo.Name + " offers no '" + value + "'");
        }

        private static IsaSlotEntry EntryFor(List<IsaSlotEntry> entries, int slot)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].Slot == slot)
                {
                    return entries[i];
                }
            }
            Assert.Fail("nothing saved for slot " + slot);
            return null!;
        }

        private static bool Has(List<Control> found, string name)
        {
            for (int i = 0; i < found.Count; i++)
            {
                if (found[i].Name == name)
                {
                    return true;
                }
            }
            return false;
        }

        private static T Find<T>(List<Control> found, string name)
            where T : Control
        {
            for (int i = 0; i < found.Count; i++)
            {
                if (found[i] is T match && match.Name == name)
                {
                    return match;
                }
            }
            Assert.Fail("no " + typeof(T).Name + " named " + name + " in the window");
            return null!;
        }

        private static void Click(List<Control> found, string content)
        {
            for (int i = 0; i < found.Count; i++)
            {
                if (found[i] is Button button && (button.Content as string) == content)
                {
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    return;
                }
            }
            Assert.Fail("no button '" + content + "'");
        }
    }
}
