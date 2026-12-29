//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text.Json;
using NUnit.Framework;

namespace RetroCore.Buses.Isa.Tests
{
    /// <summary>
    /// The card list (<see cref="IsaCardSetup"/>): its text form (the machine's arguments and an
    /// .ini line), its saved form (the IsaSlots section), the warnings in plain words, and the
    /// serial port rows, on a board of two 8-bit and two 16-bit slots.
    /// </summary>
    [TestFixture]
    public class IsaCardSetupTests
    {
        private static readonly IsaSlotWidth[] Board = { IsaSlotWidth.Bits8, IsaSlotWidth.Bits16, IsaSlotWidth.Bits16, IsaSlotWidth.Bits8 };

        /// <summary>
        /// Arguments read into a list and written out again give the same text, with jumpers at
        /// their default setting left out, every slot named, and port lines after their slot.
        /// </summary>
        [Test]
        public void Arguments_ReadAndWrittenAgain_GiveTheSameText()
        {
            IsaCardCatalogue catalogue = Catalogue();
            IsaCardSetup setup = new IsaCardSetup(Board);
            string[] given = { "--isa4.port2=tcp-server:2323" };
            Assert.That(setup.TryApplyArg("--isa1=test8,base=310,irq=5", catalogue, out string e1), Is.True, e1);
            Assert.That(setup.TryApplyArg("--isa4=testserial", catalogue, out string e2), Is.True, e2);
            Assert.That(setup.TryApplyArg(given[0], catalogue, out string e3), Is.True, e3);

            string[] args = setup.ToArgs(catalogue);
            Assert.That(args, Is.EqualTo(new[]
            {
                "--isa1=test8,base=310", "--isa2=empty", "--isa3=empty", "--isa4=testserial", "--isa4.port2=tcp-server:2323",
            }));

            IsaCardSetup again = new IsaCardSetup(Board);
            for (int i = 0; i < args.Length; i++)
            {
                Assert.That(again.TryApplyArg(args[i], catalogue, out string error), Is.True, error);
            }
            Assert.That(again.ToArgs(catalogue), Is.EqualTo(args));
            Assert.That(again.ToIniLine("pcat486", catalogue), Is.EqualTo("machine.start pcat486 --args \"--isa-list=4 " + string.Join(" ", args) + "\""));
        }

        /// <summary>
        /// A hexadecimal jumper may be written as the manual writes it (310h) and is kept as the
        /// card writes it; a <c>--isaN=</c> line sets the whole slot, so the slot's earlier port
        /// setting goes back to the default.
        /// </summary>
        [Test]
        public void SlotLine_SetsTheWholeSlot_AndHexMayCarryAnH()
        {
            IsaCardCatalogue catalogue = Catalogue();
            IsaCardSetup setup = new IsaCardSetup(Board);
            Assert.That(setup.TryApplyArg("--isa1=testserial", catalogue, out _), Is.True);
            Assert.That(setup.TryApplyArg("--isa1.port1=none", catalogue, out _), Is.True);
            Assert.That(setup.TryApplyArg("--ISA1=TestSerial,Base=2A0H", catalogue, out string error), Is.True, error);

            Assert.That(setup.JumperIn(1, "base"), Is.EqualTo("2A0"));
            Assert.That(setup.PortConnection(1, 1), Is.Null, "the port went back to the default");
        }

        /// <summary>
        /// Decision D5: a card moved to another slot (taken out of one and the same kind put in
        /// another, in either order) takes its jumpers and its serial port settings along, and
        /// the slot it left is empty with nothing set.
        /// </summary>
        /// <param name="putInFirst">
        /// True to put the card in slot 1 before taking it out of slot 4.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void MovedCard_TakesItsJumpersAndPortSettingsAlong(bool putInFirst)
        {
            IsaCardCatalogue catalogue = Catalogue();
            IsaCardSetup setup = new IsaCardSetup(Board);
            setup.SetCard(4, "testserial");
            setup.SetJumper(4, "base", "300");
            setup.SetPortConnection(4, 2, "tcp-server:2323");

            if (putInFirst)
            {
                setup.SetCard(1, "testserial");
                setup.ClearSlot(4);
            }
            else
            {
                setup.ClearSlot(4);
                setup.SetCard(1, "testserial");
            }

            Assert.That(setup.ToArgs(catalogue), Is.EqualTo(new[]
            {
                "--isa1=testserial,base=300", "--isa1.port2=tcp-server:2323", "--isa2=empty", "--isa3=empty", "--isa4=empty",
            }));
        }

        /// <summary>
        /// Another card put in the slot a card was taken out of, or a card of another kind put in
        /// elsewhere, takes nothing: only the same kind of card gets the settings back, and the
        /// copy of a list (<see cref="IsaCardSetup.Clone"/>) remembers the card taken out too.
        /// </summary>
        [Test]
        public void OnlyTheSameKindOfCard_GetsTheSettingsOfOneTakenOut()
        {
            IsaCardCatalogue catalogue = Catalogue();
            IsaCardSetup setup = new IsaCardSetup(Board);
            setup.SetCard(4, "testserial");
            setup.SetPortConnection(4, 1, "modem:2324");
            setup.SetCard(4, "test8");
            setup.SetCard(2, "test16");
            Assert.That(setup.PortsSet(4), Is.Empty);
            Assert.That(setup.PortsSet(2), Is.Empty);

            IsaCardSetup copy = setup.Clone();
            copy.SetCard(3, "testserial");
            Assert.That(copy.PortConnection(3, 1), Is.EqualTo("modem:2324"));
            Assert.That(setup.PortsSet(3), Is.Empty, "the copy is its own list");
        }

        /// <summary>
        /// Only a card put in by the change just before takes the settings of a card of its kind
        /// taken out: one that has been in its slot while something else changed keeps nothing
        /// of it, the settings wait for the next card of that kind put in, and after
        /// <see cref="IsaCardSetup.ForgetMoves"/> nothing waits at all.
        /// </summary>
        [Test]
        public void ACardInItsSlotForAWhile_NeverTakesTheSettingsOfOneTakenOut()
        {
            IsaCardSetup setup = new IsaCardSetup(Board);
            setup.SetCard(4, "testserial");
            setup.SetPortConnection(4, 1, "modem:2324");
            setup.SetCard(1, "testserial");
            setup.SetCard(2, "test16");
            setup.ClearSlot(4);
            Assert.That(setup.PortsSet(1), Is.Empty, "slot 1's card was not the change just before");

            IsaCardSetup forgot = setup.Clone();
            forgot.ForgetMoves();
            forgot.SetCard(3, "testserial");
            Assert.That(forgot.PortsSet(3), Is.Empty, "nothing waits after ForgetMoves");

            setup.SetCard(3, "testserial");
            Assert.That(setup.PortConnection(3, 1), Is.EqualTo("modem:2324"), "the next card of that kind put in gets them");

            setup.SetCard(4, "testserial");
            setup.ForgetMoves();
            setup.ClearSlot(3);
            Assert.That(setup.PortsSet(4), Is.Empty, "ForgetMoves also ends a move half done");
        }

        /// <summary>
        /// In the text form a card moved with <c>--isa4=empty</c> and <c>--isa1=testserial</c>,
        /// in either order, takes its port settings along; its jumpers are what the
        /// <c>--isa1=</c> line says (here the default setting), as every <c>--isaN=</c> line's.
        /// </summary>
        /// <param name="putInFirst">
        /// True for the <c>--isa1=</c> line before the <c>--isa4=empty</c> line.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void MovedCardInTheTextForm_TakesItsPortSettingsAlong(bool putInFirst)
        {
            IsaCardCatalogue catalogue = Catalogue();
            IsaCardSetup setup = new IsaCardSetup(Board);
            Assert.That(setup.TryApplyArg("--isa4=testserial,base=300", catalogue, out string e1), Is.True, e1);
            Assert.That(setup.TryApplyArg("--isa4.port2=tcp-server:2323", catalogue, out string e2), Is.True, e2);

            string[] move = putInFirst
                ? new[] { "--isa1=testserial", "--isa4=empty" }
                : new[] { "--isa4=empty", "--isa1=testserial" };
            for (int i = 0; i < move.Length; i++)
            {
                Assert.That(setup.TryApplyArg(move[i], catalogue, out string error), Is.True, error);
            }

            Assert.That(setup.ToArgs(catalogue), Is.EqualTo(new[]
            {
                "--isa1=testserial", "--isa1.port2=tcp-server:2323", "--isa2=empty", "--isa3=empty", "--isa4=empty",
            }));
        }

        /// <summary>
        /// Each kind of mistake is refused in plain words, starting with the slot, and leaves the
        /// list as it was.
        /// </summary>
        /// <param name="arg">
        /// The argument.
        /// </param>
        /// <param name="expected">
        /// The error.
        /// </param>
        [TestCase("--isa1=sb16", "isa1: there is no card called 'sb16'. The cards are ")]
        [TestCase("--isa1=test8,base=320", "isa1: jumper 'base' (I/O base) of the Test 8-bit card can be 300, 310, not '320'.")]
        [TestCase("--isa1=test8,dma=1", "isa1: the Test 8-bit card has no jumper 'dma'; its jumpers are base, irq.")]
        [TestCase("--isa1=test8,base", "isa1: 'base' should be JUMPER=VALUE, for example base=300.")]
        [TestCase("--isa5=test8", "isa5: this machine has slots 1 to 4.")]
        [TestCase("--isa1=empty,base=300", "isa1: an empty slot has no jumpers.")]
        [TestCase("--isa2.port1=none", "isa2.port1: slot 2 is empty, so it has no serial port.")]
        [TestCase("--isa1.port=none", "isa1: a serial port setting is written --isa1.portM=CONNECTION")]
        [TestCase("--isa1.port1=", "isa1.port1: say what the port is connected to")]
        [TestCase("--isa1:test8", "isa1: write --isa1=CARD[,JUMPER=VALUE...]")]
        public void BadArgument_IsRefusedInPlainWords_AndChangesNothing(string arg, string expected)
        {
            IsaCardCatalogue catalogue = Catalogue();
            IsaCardSetup setup = new IsaCardSetup(Board);
            Assert.That(setup.TryApplyArg("--isa1=test8,irq=10", catalogue, out _), Is.True);
            string[] before = setup.ToArgs(catalogue);

            Assert.That(setup.TryApplyArg(arg, catalogue, out string error), Is.False);
            Assert.That(error, Does.StartWith(expected));
            Assert.That(setup.ToArgs(catalogue), Is.EqualTo(before));
        }

        /// <summary>
        /// The saved form survives a trip through a JSON settings file: only fitted slots are
        /// written, jumpers at their default setting are left out, ports are keyed by number, and
        /// reading it back gives the same list.
        /// </summary>
        [Test]
        public void SavedForm_RoundTripsThroughJson()
        {
            IsaCardCatalogue catalogue = Catalogue();
            IsaCardSetup setup = new IsaCardSetup(Board);
            setup.TryApplyArg("--isa2=test16", catalogue, out _);
            setup.TryApplyArg("--isa4=testserial,base=300", catalogue, out _);
            setup.TryApplyArg("--isa4.port1=modem:2324", catalogue, out _);

            string json = JsonSerializer.Serialize(setup.ToEntries(catalogue));
            Assert.That(json, Is.EqualTo(
                "[{\"Slot\":2,\"Card\":\"test16\",\"Jumpers\":null,\"Ports\":null}," +
                "{\"Slot\":4,\"Card\":\"testserial\",\"Jumpers\":{\"base\":\"300\"},\"Ports\":{\"1\":\"modem:2324\"}}]"));

            List<IsaSlotEntry>? read = JsonSerializer.Deserialize<List<IsaSlotEntry>>(json);
            List<string> problems = new List<string>();
            IsaCardSetup again = IsaCardSetup.FromEntries(Board, read, catalogue, problems);
            Assert.That(problems, Is.Empty);
            Assert.That(again.ToArgs(catalogue), Is.EqualTo(setup.ToArgs(catalogue)));
        }

        /// <summary>
        /// A saved file with a slot the board does not have, a card the machine cannot build, a
        /// jumper value the card does not offer and a port that is not a number is read as far
        /// as it goes, and each problem is said in plain words.
        /// </summary>
        [Test]
        public void SavedFormWithMistakes_IsReadAsFarAsItGoes()
        {
            List<IsaSlotEntry> saved = new List<IsaSlotEntry>
            {
                new IsaSlotEntry { Slot = 9, Card = "test8" },
                new IsaSlotEntry { Slot = 1, Card = "gone" },
                new IsaSlotEntry
                {
                    Slot = 2,
                    Card = "test8",
                    Jumpers = new Dictionary<string, string> { ["base"] = "999", ["irq"] = "10" },
                    Ports = new Dictionary<string, string> { ["one"] = "none" },
                },
            };
            List<string> problems = new List<string>();
            IsaCardSetup setup = IsaCardSetup.FromEntries(Board, saved, Catalogue(), problems);

            Assert.That(setup.ToArgs(Catalogue()), Is.EqualTo(new[] { "--isa1=empty", "--isa2=test8,irq=10", "--isa3=empty", "--isa4=empty" }));
            Assert.That(problems, Is.EqualTo(new[]
            {
                "A saved card is for slot 9; this machine has slots 1 to 4, so it is left out.",
                "Slot 1: the saved card 'gone' is not one this machine can build, so the slot is left empty.",
                "Slot 2 (Test 8-bit card): jumper 'base' (I/O base) of the Test 8-bit card can be 300, 310, not '999'. It is left at its default setting.",
                "Slot 2: 'one' is not a serial port number, so its setting is left out.",
            }));
        }

        /// <summary>
        /// The warnings say in plain words what is wrong, and never stop the list: a 16-bit card
        /// in an 8-bit slot, a jumper asking for a line the connector does not carry, a setting
        /// for a port the card does not have, and two cards on the same ports.
        /// </summary>
        [Test]
        public void Warnings_SayWhatIsWrong_InPlainWords()
        {
            IsaCardCatalogue catalogue = Catalogue();
            IsaCardSetup setup = new IsaCardSetup(Board);
            setup.TryApplyArg("--isa1=test16", catalogue, out _);
            setup.TryApplyArg("--isa2=test8,irq=10", catalogue, out _);
            setup.TryApplyArg("--isa3=test8", catalogue, out _);
            setup.TryApplyArg("--isa4=testserial,base=300", catalogue, out _);
            setup.TryApplyArg("--isa4.port3=none", catalogue, out _);

            List<IsaSetupWarning> warnings = setup.FindWarnings(catalogue, Resolve);
            string[] texts = new string[warnings.Count];
            for (int i = 0; i < texts.Length; i++)
            {
                texts[i] = warnings[i].Text;
            }
            Assert.That(texts, Is.EqualTo(new[]
            {
                "Slot 1 is an 8-bit slot and the Test 16-bit card is a 16-bit card. A 16-bit card in an 8-bit slot is not emulated, so the machine leaves the slot empty.",
                "Slot 2: the Test 8-bit card is set to IRQ 10, which its 8-bit connector does not carry, so the machine leaves the slot empty.",
                "Slot 4: the Test serial card has 2 serial ports, so the setting for serial port 3 is not used.",
                "Slot 3 (Test 8-bit card) uses I/O ports 300h-303h and slot 4 (Test serial card) uses I/O ports 300h-307h, which overlap.",
            }));
            Assert.That(warnings[3].IsAbout(3) && warnings[3].IsAbout(4), Is.True, "a clash is about both slots");
            Assert.That(warnings[3].IsAbout(1), Is.False);
        }

        /// <summary>
        /// The serial port rows list every port of every card that can be fitted, with the name
        /// the guest gives it for the jumpers and the connection set for it.
        /// </summary>
        [Test]
        public void SerialPorts_ListEveryPortOfEveryCard_WithItsGuestNameAndConnection()
        {
            IsaCardCatalogue catalogue = Catalogue();
            IsaCardSetup setup = new IsaCardSetup(Board);
            setup.TryApplyArg("--isa1=testserial,base=2A0", catalogue, out _);
            setup.TryApplyArg("--isa1.port2=tcp-server:2323", catalogue, out _);
            setup.TryApplyArg("--isa3=test8", catalogue, out _);

            List<IsaPlannedSerialPort> ports = setup.SerialPorts(catalogue, Resolve);
            Assert.That(ports.Count, Is.EqualTo(2));
            Assert.That(ports[0].Slot, Is.EqualTo(1));
            Assert.That(ports[0].CardName, Is.EqualTo("Test serial card"));
            Assert.That(ports[0].GuestName, Is.EqualTo("port A at 2A0h"));
            Assert.That(ports[0].Connection, Is.Null);
            Assert.That(ports[1].Number, Is.EqualTo(2));
            Assert.That(ports[1].GuestName, Is.EqualTo("port B at 2A0h"));
            Assert.That(ports[1].Connection, Is.EqualTo("tcp-server:2323"));
        }

        /// <summary>
        /// A dropdown shows a jumper choice in the card's own words when it has some, and a bare
        /// hexadecimal value with an h after it.
        /// </summary>
        [Test]
        public void ChoiceText_IsTheCardsWords_OrHexWithAnH()
        {
            IsaCardInfo serial = Catalogue().Find("testserial")!;
            IsaCardInfo test8 = Catalogue().Find("test8")!;
            Assert.That(IsaCardSetup.ChoiceText(serial.Jumpers[0], "2A0"), Is.EqualTo("2A0h-2A7h (factory setting)"));
            Assert.That(IsaCardSetup.ChoiceText(test8.Jumpers[0], "310"), Is.EqualTo("310h"));
            Assert.That(IsaCardSetup.ChoiceText(test8.Jumpers[1], "10"), Is.EqualTo("10"));
        }

        /// <summary>
        /// Only arguments that start with --isa and a slot number are card arguments.
        /// </summary>
        /// <param name="arg">
        /// The argument.
        /// </param>
        /// <param name="expected">
        /// Whether it is one.
        /// </param>
        [TestCase("--isa1=serial", true)]
        [TestCase("--ISA12.port1=none", true)]
        [TestCase("--isa=serial", false)]
        [TestCase("--isapnp=true", false)]
        [TestCase("--ne2000=true", false)]
        [TestCase(null, false)]
        public void IsSetupArg_KnowsACardArgument(string? arg, bool expected)
        {
            Assert.That(IsaCardSetup.IsSetupArg(arg), Is.EqualTo(expected));
        }

        /// <summary>
        /// A free slot for a card is one of its own width first (an 8-bit card keeps the 16-bit
        /// slots free), then any slot it fits; a 16-bit card never gets an 8-bit slot.
        /// </summary>
        [Test]
        public void FindFreeSlot_TakesTheCardsOwnWidthFirst()
        {
            IsaCardCatalogue catalogue = Catalogue();
            IsaCardInfo eight = catalogue.Find("test8")!;
            IsaCardInfo sixteen = catalogue.Find("test16")!;
            IsaCardSetup setup = new IsaCardSetup(Board);
            Assert.That(setup.FindFreeSlot(eight), Is.EqualTo(1));
            Assert.That(setup.FindFreeSlot(sixteen), Is.EqualTo(2));

            setup.SetCard(1, "test8");
            setup.SetCard(4, "test8");
            Assert.That(setup.FindFreeSlot(eight), Is.EqualTo(2), "no 8-bit slot is left, so a 16-bit one");

            setup.SetCard(2, "test16");
            setup.SetCard(3, "test16");
            Assert.That(setup.FindFreeSlot(eight), Is.EqualTo(0));
            Assert.That(setup.FindFreeSlot(sixteen), Is.EqualTo(0));
        }

        /// <summary>
        /// A card is found by its id, and by a jumper setting, the default setting counting where
        /// the list sets none.
        /// </summary>
        [Test]
        public void FindCard_FindsByIdAndJumperSetting()
        {
            IsaCardCatalogue catalogue = Catalogue();
            IsaCardSetup setup = new IsaCardSetup(Board);
            setup.SetCard(1, "testserial");
            setup.SetCard(4, "testserial");
            setup.SetJumper(4, "base", "300");

            Assert.That(setup.FindCard("testserial", null, null, catalogue), Is.EqualTo(1));
            Assert.That(setup.FindCard("testserial", "base", "2A0", catalogue), Is.EqualTo(1), "the default setting counts");
            Assert.That(setup.FindCard("testserial", "base", "300", catalogue), Is.EqualTo(4));
            Assert.That(setup.FindCard("test16", null, null, catalogue), Is.EqualTo(0));
        }

        /// <summary>
        /// Older settings that put cards in or out are taken out of the saved settings; with no
        /// card list saved they become the machine's default list with them applied, of the
        /// version written now, and what did not fit is named. With a card list saved they are only
        /// dropped, and settings that are not older ones stay.
        /// </summary>
        [Test]
        public void TakeOldSettings_TurnsThemIntoCardsOnce_AndDropsThemFromTheSettings()
        {
            OldSettingsMachine machine = new OldSettingsMachine();
            Dictionary<string, string> options = new Dictionary<string, string> { ["cards"] = "5", ["speed"] = "fast" };
            Assert.That(IsaCardSetup.HasOldSettings(machine, options), Is.True);

            List<string> left = new List<string>();
            IsaCardSetup? converted = IsaCardSetup.TakeOldSettings(machine, options, null, left);

            Assert.That(converted, Is.Not.Null);
            Assert.That(converted!.ListVersion, Is.EqualTo(IsaCardSetup.CurrentListVersion));
            Assert.That(converted.CardIn(1), Is.EqualTo("test8"), "the default card stays");
            Assert.That(converted.CardIn(4), Is.EqualTo("test8"), "the first free 8-bit slot");
            Assert.That(converted.CardIn(2), Is.EqualTo("test8"));
            Assert.That(converted.CardIn(3), Is.EqualTo("test8"));
            Assert.That(left, Is.EqualTo(new[] { "card 5 of 5 found no free slot" }));
            Assert.That(options.ContainsKey("cards"), Is.False, "never written again");
            Assert.That(options["speed"], Is.EqualTo("fast"));
            Assert.That(IsaCardSetup.HasOldSettings(machine, options), Is.False);

            Dictionary<string, string> withList = new Dictionary<string, string> { ["cards"] = "2" };
            List<IsaSlotEntry> saved = new List<IsaSlotEntry> { new IsaSlotEntry { Slot = 2, Card = "test16" } };
            Assert.That(IsaCardSetup.TakeOldSettings(machine, withList, saved, left), Is.Null, "the saved list already says what is fitted");
            Assert.That(withList.Count, Is.EqualTo(0));
            Assert.That(machine.Applied, Is.EqualTo(1), "the older settings were turned into cards once");
        }

        // A network card has network settings of its own; the lines, the saved list and a move to
        // another slot keep them, and no other card takes them.
        [Test]
        public void ANetworkCard_HasItsOwnNetworkSettings()
        {
            IsaCardCatalogue catalogue = Catalogue();
            IsaCardSetup setup = new IsaCardSetup(Board);
            string[] lines =
            {
                "--isa1=testnet", "--isa1.net=nat", "--isa1.net-forward=tcp:2323:23", "--isa1.net-forward=udp:69:69",
                "--isa2=testnet", "--isa2.net=pcap", "--isa2.net-device=KM-TEST adapter",
            };
            for (int i = 0; i < lines.Length; i++)
            {
                Assert.That(setup.TryApplyArg(lines[i], catalogue, out string error), Is.True, error);
            }
            Assert.That(setup.NetworkSetting(1, "net-forward"), Is.EqualTo("tcp:2323:23;udp:69:69"));

            string[] written = setup.ToArgs(catalogue);
            for (int i = 0; i < lines.Length; i++)
            {
                Assert.That(written[i], Is.EqualTo(lines[i]));
            }

            List<string> problems = new List<string>();
            IsaCardSetup read = IsaCardSetup.FromEntries(Board, setup.ToEntries(catalogue), catalogue, problems);
            Assert.That(problems, Is.Empty);
            Assert.That(read.ToArgs(catalogue), Is.EqualTo(written));

            read.ClearSlot(1);
            read.SetCard(3, "testnet");
            Assert.That(read.NetworkSetting(3, "net"), Is.EqualTo("nat"), "a card moved to another slot takes its network along");
            Assert.That(read.Clone().NetworkSetting(3, "net-forward"), Is.EqualTo("tcp:2323:23;udp:69:69"));

            Assert.That(setup.TryApplyArg("--isa1=testnet", catalogue, out _), Is.True);
            Assert.That(setup.HasNetworkSettings(1), Is.False, "a card line sets the whole slot");
            Assert.That(setup.TryApplyArg("--isa3.net=nat", catalogue, out string empty), Is.False);
            Assert.That(empty, Does.Contain("empty"));
            Assert.That(setup.TryApplyArg("--isa3=test8", catalogue, out _), Is.True);
            Assert.That(setup.TryApplyArg("--isa3.net=nat", catalogue, out string other), Is.False);
            Assert.That(other, Does.Contain("not a network card"));
        }

        // Settings saved before each card had its own go to the cards, also into a saved list.
        [TestCase("nat", "", "nat", "nat", "tcp:2323:23", null)]
        [TestCase("nat", "2", null, "nat", null, "tcp:2323:23")]
        [TestCase("listen:3094", "", "listen:3094", null, "tcp:2323:23", null)]
        public void TheMachinesOneNetwork_GoesToItsNetworkCards(string net, string card, string? first, string? second, string? firstForward, string? secondForward)
        {
            IsaCardCatalogue catalogue = Catalogue();
            Dictionary<string, string> old = new Dictionary<string, string> { ["net"] = net, ["net-card"] = card, ["net-forward"] = "tcp:2323:23" };
            IsaCardSetup setup = new IsaCardSetup(Board);
            setup.SetCard(1, "testnet");
            setup.SetCard(3, "testnet");
            List<string> left = new List<string>();
            setup.TakeMachineNetwork(old, catalogue, left);
            Assert.That(left, Is.Empty);
            Assert.That(setup.NetworkSetting(1, "net"), Is.EqualTo(first));
            Assert.That(setup.NetworkSetting(3, "net"), Is.EqualTo(second));
            Assert.That(setup.NetworkSetting(1, "net-forward"), Is.EqualTo(firstForward));
            Assert.That(setup.NetworkSetting(3, "net-forward"), Is.EqualTo(secondForward));

            List<IsaSlotEntry> saved = new List<IsaSlotEntry> { new IsaSlotEntry { Slot = 1, Card = "testnet" }, new IsaSlotEntry { Slot = 3, Card = "testnet" } };
            OldSettingsMachine machine = new OldSettingsMachine();
            Assert.That(IsaCardSetup.TakeOldSettings(machine, old, saved, left), Is.Null);
            Assert.That(old, Is.Empty, "read once");
            Assert.That(saved[0].Network?["net"], Is.EqualTo(first));
            Assert.That(saved[1].Network?["net"], Is.EqualTo(second));

            IsaCardSetup none = new IsaCardSetup(Board);
            none.TakeMachineNetwork(new Dictionary<string, string> { ["net"] = "nat" }, catalogue, left);
            Assert.That(left.Count, Is.EqualTo(1));
            Assert.That(left[0], Does.Contain("no slot has a network card"));
        }

        // The three test cards.
        private static IsaCardCatalogue Catalogue()
        {
            IsaCardCatalogue catalogue = new IsaCardCatalogue();
            catalogue.Scan(typeof(IsaCardSetupTests).Assembly);
            return catalogue;
        }

        // A card of each test type, as a machine's GetCardForPlanning gives one.
        private static IIsaCard? Resolve(string cardId)
        {
            switch (cardId)
            {
                case "test8": return new TestCard8("planning");
                case "test16": return new TestCard16();
                case "testserial": return new TestSerialCard();
                default: return null;
            }
        }

        // A machine on the test board with one older setting, "cards=N": N test8 cards in all,
        // each new one in a free slot (FindFreeSlot); a card that finds none is named.
        private sealed class OldSettingsMachine : IIsaCardMachine
        {
            private readonly IsaCardCatalogue _catalogue = Catalogue();

            public int Applied { get; private set; }

            public IsaCardCatalogue CardCatalogue => _catalogue;

            public IReadOnlyList<string> OptionsCoveredByCards => new[] { "cards", "net", "net-device", "net-card", "net-forward" };

            public string SerialConnectionOptionName => "tty0";

            public string DefaultSerialConnection => "terminal";

            public IsaCardSetup DefaultCardSetup()
            {
                IsaCardSetup setup = new IsaCardSetup(Board);
                setup.SetCard(1, "test8");
                return setup;
            }

            public List<string> ApplyOldSettings(IsaCardSetup setup, IReadOnlyDictionary<string, string> settings)
            {
                Applied++;
                List<string> left = new List<string>();
                int wanted = int.Parse(settings["cards"], System.Globalization.CultureInfo.InvariantCulture);
                IsaCardInfo info = _catalogue.Find("test8")!;
                for (int n = 2; n <= wanted; n++)
                {
                    int slot = setup.FindFreeSlot(info);
                    if (slot == 0)
                    {
                        left.Add("card " + n + " of " + wanted + " found no free slot");
                        continue;
                    }
                    setup.SetCard(slot, "test8");
                }
                return left;
            }

            public IsaCardSetup CurrentCardSetup() => DefaultCardSetup();

            public IIsaCard? GetCardForPlanning(string cardId) => Resolve(cardId);

            public IReadOnlyList<string> CardSetupProblems() => Array.Empty<string>();

            public string CardDetails(IsaCardSetup setup, int slot) => string.Empty;
        }
    }

    /// <summary>
    /// A test network card: it is only planned, never fitted.
    /// </summary>
    [IsaCard(Id = "testnet", Name = "Test network card", Width = IsaSlotWidth.Bits8, IsNetworkCard = true)]
    public sealed class TestNetworkCard : IIsaCard
    {
        /// <inheritdoc/>
        public IsaResources GetResources(IsaJumperSettings settings) => new IsaResources();

        /// <inheritdoc/>
        public IReadOnlyList<IsaSerialPort> GetSerialPorts(IsaJumperSettings settings) => Array.Empty<IsaSerialPort>();

        /// <inheritdoc/>
        public void Install(IIsaSlot slot, IsaJumperSettings settings, IsaCardRoms roms)
        {
            throw new NotSupportedException("The test network card is only planned, never fitted.");
        }

        /// <inheritdoc/>
        public void Uninstall()
        {
        }

        /// <inheritdoc/>
        public void Reset()
        {
        }
    }

    /// <summary>
    /// A test card with two serial ports on eight ports at 300h or 2A0h, sharing IRQ 3.
    /// </summary>
    [IsaCard(Id = "testserial", Name = "Test serial card", Width = IsaSlotWidth.Bits8)]
    [IsaJumper("base", "I/O base", Choices = "2A0|300", Default = "2A0", Hex = true,
        Labels = "2A0=2A0h-2A7h (factory setting)|300=300h-307h")]
    public sealed class TestSerialCard : IIsaCard
    {
        /// <inheritdoc/>
        public IsaResources GetResources(IsaJumperSettings settings)
        {
            uint basePort = (uint)settings.GetNumber("base");
            return new IsaResources().AddPorts(basePort, basePort + 7).AddIrq(3);
        }

        /// <inheritdoc/>
        public IReadOnlyList<IsaSerialPort> GetSerialPorts(IsaJumperSettings settings)
        {
            string at = " at " + settings.Get("base") + "h";
            return new IsaSerialPort[]
            {
                new IsaSerialPort(1, "port A" + at, null!, null!),
                new IsaSerialPort(2, "port B" + at, null!, null!),
            };
        }

        /// <inheritdoc/>
        public void Install(IIsaSlot slot, IsaJumperSettings settings, IsaCardRoms roms)
        {
            throw new NotSupportedException("The test serial card is only planned, never fitted.");
        }

        /// <inheritdoc/>
        public void Uninstall()
        {
        }

        /// <inheritdoc/>
        public void Reset()
        {
        }
    }
}
