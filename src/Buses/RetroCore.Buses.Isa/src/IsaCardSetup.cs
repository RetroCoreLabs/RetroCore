//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// A machine's card list: which card is in which numbered slot, the jumpers of each card that
    /// differ from the default setting, and what each card's serial ports are connected to.
    /// </summary>
    /// <remarks>
    /// <para>This is the shared model of ISA design phase 2. A configuration window edits it, a
    /// host saves it with the machine's settings (<see cref="ToEntries"/> and
    /// <see cref="FromEntries(IIsaCardMachine, IReadOnlyList{IsaSlotEntry}, List{string})"/>), and it reaches the machine as the machine's own arguments
    /// (<see cref="ToArgs"/> and <see cref="TryApplyArg"/>), which are also a line of an .ini
    /// startup script (<see cref="ToIniLine"/>). The text form:</para>
    /// <para><c>--isa3=ne2000,io=320,irq=3</c> puts that card in slot 3 with those jumpers; a
    /// jumper not named is at its default setting. <c>--isa1=empty</c> empties slot 1.
    /// <c>--isa3.port1=tcp-server:2323</c> says what serial port 1 of the card in slot 3 is
    /// connected to. A <c>--isaN=</c> line sets the whole slot, so its port lines follow it.</para>
    /// <para>Any card may be put in any slot: a card that does not fit the slot's width, and two
    /// cards that claim the same port, address, interrupt line or DMA channel, are warnings
    /// (<see cref="FindWarnings"/>), never a refusal (decision D4).</para>
    /// <para>A serial port's setting belongs to the card and the port's number on it (decision
    /// D5), not to the slot, so fitting another card in another slot moves no connection, and
    /// moving a card to another slot takes its settings along. A move is a card taken out of one
    /// slot and the same kind of card put in another, in either order: the list keeps what a
    /// card taken out had (<see cref="SetCard"/>, <see cref="ClearSlot"/>) and gives it to the
    /// next card of that kind put in, or to a card of that kind put in by the change just before
    /// with nothing set yet (<see cref="ForgetMoves"/> starts afresh). In the text form a move is <c>--isa1=empty --isa5=serial</c>: the port settings go
    /// along, and the jumpers are what the <c>--isa5=</c> line says, as every <c>--isaN=</c>
    /// line's jumpers are.</para>
    /// </remarks>
    public sealed class IsaCardSetup
    {
        private readonly IsaSlotWidth[] _widths;
        private readonly SlotChoice[] _slots;

        // What the cards taken out of a slot had, most recent last, so a card put in another
        // slot gets its settings back (decision D5: a port's setting belongs to the card).
        private readonly List<SlotChoice> _takenOut = new List<SlotChoice>();

        // The slot of the card put in by the change just before, with nothing set, and what it
        // takes over from a card of its kind taken out by the next change (the second half of a
        // move done in that order); 0 when there is none. Only the change just before counts, so
        // a card that has been in its slot for a while never takes another card's settings.
        private int _waitingSlot;
        private CarryKind _waitingCarry;

        /// <summary>
        /// The start of every card list argument, as in <c>--isa3=serial</c>.
        /// </summary>
        public const string ArgPrefix = "--isa";

        /// <summary>
        /// The card value of an empty slot, as in <c>--isa1=empty</c>.
        /// </summary>
        public const string EmptySlot = "empty";

        /// <summary>
        /// The version of the card list form written now: a list of this version is taken
        /// exactly as written, with any number of the cards that were once on the board (0, 1,
        /// 2 or more disk cards).
        /// </summary>
        /// <remarks>
        /// <para>Version 1 (no marker) is every list written before 2026-11-18. When such a whole
        /// list holds none of the cards that were on the board (<see cref="IsaCardAttribute.WasOnBoard"/>)
        /// they are put back (<see cref="KeepCardsThatWereOnBoard"/>), because it was written
        /// before those cards could be named. Version 2 (Ronny's decision of 2026-11-17: "of
        /// course we should support plugging in 1 or 0 or 2 or 4") is kept as written, so a list
        /// with no disk card stays without one, but it still gets the video card back: version 3
        /// (2026-11-18) is the first written after the PC/AT's video card became a card
        /// (<see cref="IsaCardAttribute.NamedFromListVersion"/>), so a list of version 3 is kept
        /// exactly as written, with or without a video card. Version 4 (2026-11-20) is the first
        /// written after the PC/XT's display chips became cards (the MDA and CGA cards), so an XT
        /// list of version 3, which names no display card, gets the XT's default display card
        /// back; a PC/AT list of version 3 is unchanged, since the AT's default list has neither.</para>
        /// <para>The text form carries it as <see cref="ListVersionArgPrefix"/> (<c>--isa-list=4</c>),
        /// written first by <see cref="ToIniLine"/> and <see cref="ArgsForSaved(IIsaCardMachine, IReadOnlyList{IsaSlotEntry}, int, List{string})"/>;
        /// a host keeps it beside the saved slots and passes it to
        /// <see cref="FromEntries(IIsaCardMachine, IReadOnlyList{IsaSlotEntry}, int, List{string})"/>.</para>
        /// </remarks>
        public const int CurrentListVersion = 4;

        /// <summary>
        /// The start of the list version argument, as in <c>--isa-list=4</c> (<see cref="CurrentListVersion"/>).
        /// </summary>
        public const string ListVersionArgPrefix = "--isa-list=";

        /// <summary>
        /// The help text of the card list arguments, one line per form, for a command's help and
        /// a machine's option list.
        /// </summary>
        public const string ArgsHelp =
            "--isaN=CARD[,JUMPER=VALUE...] puts a card in slot N with those jumpers; a jumper not named is at its default setting. " +
            "--isaN=empty empties slot N. " +
            "--isaN.portM=CONNECTION says what serial port M of the card in slot N is connected to " +
            "(terminal, tcp-server:PORT, tcp-client:HOST:PORT, modem:PORT, isp, isp-slip, mouse or none). " +
            "On a network card, --isaN.net=nat (or pcap, udp, listen:PORT, hub:PORT, tcp:HOST:PORT, none) says what its network is, " +
            "--isaN.net-device=NAME the adapter for pcap, and --isaN.net-forward=RULE a port forwarded with nat (again for more rules). " +
            "A --isaN= line sets the whole slot, so its port and network lines come after it. " +
            "A card moved with --isaN=empty and --isaM=CARD takes its serial port and network settings to slot M. " +
            "--isa-list=4 (written first in every saved list) says the list is kept exactly as written: without it, a whole list " +
            "that names none of the cards that were once on the board (the disk cards, the video card) gets them back; --isa-list=2 gets only the video card back. " +
            "In an .ini script: machine.start ID --args \"--isa-list=4 --isa1=serial,port=COM1 --isa1.port1=tcp-server:2323\". " +
            "The slots are the only place that says which cards are fitted: a machine's older settings that put cards in or out " +
            "(on the PC/AT serial-ports, adlib, ne2000, ne2000-io, ne2000-irq) are still read from old .ini lines and old saved settings " +
            "and become cards in free slots; what does not fit is left out with a message naming it.";

        // The setting that names one network card of the machine; only read from older settings.
        private const string NetCardSetting = "net-card";

        // The value of net for no network.
        private const string NoNetwork = "none";

        // A network card's own settings, and the places of two of them in the list. The same
        // names as the machines' network options (HostNetworkOptions), which this package does
        // not know.
        private static readonly string[] s_networkSettingNames = { "net", "net-device", "net-forward" };
        private const int NetIndex = 0;
        private const int ForwardIndex = 2;

        /// <summary>
        /// Builds an empty card list for a board.
        /// </summary>
        /// <param name="slotWidths">
        /// The width of each slot, slot 1 first.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="slotWidths"/> is null.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when the board has no slots.
        /// </exception>
        public IsaCardSetup(IsaSlotWidth[] slotWidths)
        {
            if (slotWidths == null) throw new ArgumentNullException(nameof(slotWidths));
            if (slotWidths.Length == 0) throw new ArgumentException("A board needs at least one slot.", nameof(slotWidths));
            _widths = (IsaSlotWidth[])slotWidths.Clone();
            _slots = new SlotChoice[slotWidths.Length];
            for (int i = 0; i < _slots.Length; i++)
            {
                _slots[i] = new SlotChoice();
            }
        }

        /// <summary>
        /// Gets the number of slots.
        /// </summary>
        public int SlotCount => _widths.Length;

        /// <summary>
        /// Gets or sets the version of the card list form this list was read from: 0 when no
        /// version was given (a list written before 2026-11-18), else the number of a
        /// <c>--isa-list=N</c> argument or of the saved list (<see cref="CurrentListVersion"/>).
        /// </summary>
        public int ListVersion { get; set; }

        /// <summary>
        /// Builds an empty card list with the slots of a bus.
        /// </summary>
        /// <param name="bus">
        /// The bus.
        /// </param>
        /// <returns>
        /// The card list.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="bus"/> is null.
        /// </exception>
        public static IsaCardSetup ForBus(IsaBus bus)
        {
            if (bus == null) throw new ArgumentNullException(nameof(bus));
            IsaSlotWidth[] widths = new IsaSlotWidth[bus.SlotCount];
            for (int i = 0; i < widths.Length; i++)
            {
                widths[i] = bus.SlotWidth(i + 1);
            }
            return new IsaCardSetup(widths);
        }

        /// <summary>
        /// Gets whether an argument is a card list argument (it starts with <c>--isa</c> and a
        /// slot number), or the list version (<c>--isa-list=N</c>).
        /// </summary>
        /// <param name="arg">
        /// One machine argument.
        /// </param>
        /// <returns>
        /// True when it is.
        /// </returns>
        public static bool IsSetupArg(string? arg)
        {
            if (arg != null && arg.StartsWith(ListVersionArgPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return arg != null
                && arg.Length > ArgPrefix.Length
                && arg.StartsWith(ArgPrefix, StringComparison.OrdinalIgnoreCase)
                && arg[ArgPrefix.Length] >= '0' && arg[ArgPrefix.Length] <= '9';
        }

        /// <summary>
        /// Reads a saved card list (the <c>IsaSlots</c> section of a machine's settings).
        /// </summary>
        /// <param name="slotWidths">
        /// The width of each slot of the machine, slot 1 first.
        /// </param>
        /// <param name="entries">
        /// The saved slots; null or empty for a list with every slot empty.
        /// </param>
        /// <param name="catalogue">
        /// The cards the machine can build.
        /// </param>
        /// <param name="problems">
        /// Gets what could not be read, in plain words: a slot the machine does not have, a card
        /// it cannot build, a jumper value the card does not offer. That part is left out and the
        /// rest is read.
        /// </param>
        /// <returns>
        /// The card list.
        /// </returns>
        public static IsaCardSetup FromEntries(IsaSlotWidth[] slotWidths, IReadOnlyList<IsaSlotEntry>? entries, IsaCardCatalogue catalogue, List<string> problems)
        {
            if (catalogue == null) throw new ArgumentNullException(nameof(catalogue));
            if (problems == null) throw new ArgumentNullException(nameof(problems));
            IsaCardSetup setup = new IsaCardSetup(slotWidths);
            if (entries == null)
            {
                return setup;
            }
            bool[] seen = new bool[setup.SlotCount];
            for (int e = 0; e < entries.Count; e++)
            {
                IsaSlotEntry? entry = entries[e];
                if (entry == null)
                {
                    continue;
                }
                if (entry.Slot < 1 || entry.Slot > setup.SlotCount)
                {
                    problems.Add("A saved card is for slot " + entry.Slot + "; this machine has slots 1 to " + setup.SlotCount + ", so it is left out.");
                    continue;
                }
                if (seen[entry.Slot - 1])
                {
                    problems.Add("Slot " + entry.Slot + " is saved twice; the second one is left out.");
                    continue;
                }
                seen[entry.Slot - 1] = true;
                if (string.IsNullOrWhiteSpace(entry.Card) || string.Equals(entry.Card.Trim(), EmptySlot, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                IsaCardInfo? info = catalogue.Find(entry.Card.Trim());
                if (info == null)
                {
                    problems.Add("Slot " + entry.Slot + ": the saved card '" + entry.Card + "' is not one this machine can build, so the slot is left empty.");
                    continue;
                }
                setup.SetCard(entry.Slot, info.Identity.Id);
                if (entry.Jumpers != null)
                {
                    Dictionary<string, string>.Enumerator jumpers = entry.Jumpers.GetEnumerator();
                    while (jumpers.MoveNext())
                    {
                        string name = jumpers.Current.Key;
                        string value = jumpers.Current.Value ?? string.Empty;
                        if (!TryCanonicalJumper(info, name, value, out IsaJumperAttribute? jumper, out string canonical, out string error))
                        {
                            problems.Add("Slot " + entry.Slot + " (" + CardName(info) + "): " + error + " It is left at its default setting.");
                            continue;
                        }
                        setup.SetJumper(entry.Slot, jumper!.Name, canonical);
                    }
                }
                if (entry.Ports != null)
                {
                    Dictionary<string, string>.Enumerator ports = entry.Ports.GetEnumerator();
                    while (ports.MoveNext())
                    {
                        string key = ports.Current.Key;
                        string value = (ports.Current.Value ?? string.Empty).Trim();
                        if (!int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out int port) || port < 1)
                        {
                            problems.Add("Slot " + entry.Slot + ": '" + key + "' is not a serial port number, so its setting is left out.");
                            continue;
                        }
                        if (value.Length == 0)
                        {
                            continue;
                        }
                        setup.SetPortConnection(entry.Slot, port, value);
                    }
                }
                if (entry.Network != null)
                {
                    Dictionary<string, string>.Enumerator network = entry.Network.GetEnumerator();
                    while (network.MoveNext())
                    {
                        string name = network.Current.Key;
                        if (!info.Identity.IsNetworkCard || FindNetworkSetting(name) < 0)
                        {
                            problems.Add("Slot " + entry.Slot + " (" + CardName(info) + "): '" + name + "' is not a setting of this card, so it is left out.");
                            continue;
                        }
                        setup.SetNetworkSetting(entry.Slot, name, network.Current.Value);
                    }
                }
            }
            // Nothing read from the file is a card being moved.
            setup.ForgetMoves();
            return setup;
        }

        /// <summary>
        /// Reads a machine's saved card list, or gives its default list when nothing is saved.
        /// </summary>
        /// <param name="machine">
        /// The machine, for its slots, its cards and its default list.
        /// </param>
        /// <param name="entries">
        /// The saved slots, or null when the machine's card list was never saved.
        /// </param>
        /// <param name="problems">
        /// Gets what could not be read, in plain words (see the other overload).
        /// </param>
        /// <returns>
        /// The card list.
        /// </returns>
        public static IsaCardSetup FromEntries(IIsaCardMachine machine, IReadOnlyList<IsaSlotEntry>? entries, List<string> problems)
        {
            return FromEntries(machine, entries, 0, problems);
        }

        /// <summary>
        /// Reads a machine's saved card list of a given version, or gives its default list when
        /// nothing is saved.
        /// </summary>
        /// <param name="machine">
        /// The machine, for its slots, its cards and its default list.
        /// </param>
        /// <param name="entries">
        /// The saved slots, or null when the machine's card list was never saved.
        /// </param>
        /// <param name="listVersion">
        /// The version saved with the list (<see cref="CurrentListVersion"/>), or 0 for a list
        /// saved without one. A list of the current version is kept exactly as saved; an older one
        /// gets back each group of cards that were on the board when it was written and that it
        /// names none of (<see cref="KeepCardsThatWereOnBoard"/>): version 2 the video card, no
        /// version the disk cards as well.
        /// </param>
        /// <param name="problems">
        /// Gets what could not be read, in plain words.
        /// </param>
        /// <returns>
        /// The card list, its <see cref="ListVersion"/> set to the version it is now.
        /// </returns>
        public static IsaCardSetup FromEntries(IIsaCardMachine machine, IReadOnlyList<IsaSlotEntry>? entries, int listVersion, List<string> problems)
        {
            if (machine == null) throw new ArgumentNullException(nameof(machine));
            IsaCardSetup defaults = machine.DefaultCardSetup();
            if (entries == null)
            {
                return defaults;
            }
            IsaCardSetup setup = FromEntries(defaults._widths, entries, machine.CardCatalogue, problems);
            if (listVersion >= CurrentListVersion)
            {
                // Saved with the version marker: any number of disk cards, as saved.
                setup.ListVersion = listVersion;
                return setup;
            }
            // A list saved before the machine's on-board hardware became cards names none of
            // those cards; it gets them back (IsaCardAttribute.WasOnBoard), each group of cards
            // that became cards after the list's version.
            setup.ListVersion = listVersion;
            List<string> left = setup.KeepCardsThatWereOnBoard(defaults, null, machine.CardCatalogue);
            for (int i = 0; i < left.Count; i++)
            {
                problems.Add(left[i]);
            }
            // With the board cards back it is a list of the form written now.
            setup.ListVersion = CurrentListVersion;
            setup.ForgetMoves();
            return setup;
        }

        /// <summary>
        /// Gives a card list the cards whose hardware was built into the board before card lists
        /// could name it (<see cref="IsaCardAttribute.WasOnBoard"/>), where the list is from
        /// before then or only meant to change other slots.
        /// </summary>
        /// <remarks>
        /// <para>Which cards count is set by this list's <see cref="ListVersion"/>: the cards
        /// whose <see cref="IsaCardAttribute.NamedFromListVersion"/> is above it (a list with no
        /// version is version 1). The cards that became cards at the same version are a group:
        /// the disk cards (version 2), the video card (version 3).</para>
        /// <para>For a whole list (<paramref name="before"/> null: a saved list, or a line naming
        /// every slot): when it holds none of a group's cards it is from before they were cards, so
        /// every one of that group the machine's default list has goes in, in its default slot when the
        /// list leaves that slot empty, else in the first free slot it fits (one of its own width
        /// first). A whole list that holds at least one card of a group is taken as it is for that group.</para>
        /// <para>For a change to a list (<paramref name="before"/> is the list before the change):
        /// such a card that the change put another card in place of goes to the first free slot it
        /// fits, with its jumpers, instead of going out. One whose slot the change emptied
        /// (<c>--isaN=empty</c>) stays out: that is asked for.</para>
        /// <para>Either way a card does not come back while the list holds another card of the
        /// kind a machine takes only one of that it is (<see cref="IsaCardAttribute.OnlyOneKind"/>):
        /// a list with the Cirrus video card does not get the VGA card back.</para>
        /// </remarks>
        /// <param name="defaults">
        /// The machine's default list, which says which of these cards the machine has and where.
        /// </param>
        /// <param name="before">
        /// The list before the change, or null when this is a whole list.
        /// </param>
        /// <param name="catalogue">
        /// The cards the machine can build.
        /// </param>
        /// <returns>
        /// In plain words, each card that found no free slot; empty when every one found one.
        /// </returns>
        public List<string> KeepCardsThatWereOnBoard(IsaCardSetup defaults, IsaCardSetup? before, IsaCardCatalogue catalogue)
        {
            if (defaults == null) throw new ArgumentNullException(nameof(defaults));
            if (catalogue == null) throw new ArgumentNullException(nameof(catalogue));
            List<string> left = new List<string>();
            if (before == null)
            {
                // Which default cards go back is decided on the list as it came, before any card
                // goes back: a list that holds a card of a group was written after that group
                // became cards, and is taken as it is for that group.
                int count = defaults.SlotCount < SlotCount ? defaults.SlotCount : SlotCount;
                bool[] putBack = new bool[count];
                for (int s = 1; s <= count; s++)
                {
                    if (defaults.IsEmpty(s))
                    {
                        continue;
                    }
                    int group = OnBoardGroup(defaults.CardIn(s), catalogue);
                    putBack[s - 1] = group != 0 && !HoldsGroup(group, catalogue) && !HoldsSameKind(defaults.CardIn(s), catalogue);
                }
                for (int s = 1; s <= count; s++)
                {
                    if (putBack[s - 1])
                    {
                        PutBack(defaults, s, s, catalogue, left);
                    }
                }
                return left;
            }
            for (int s = 1; s <= before.SlotCount && s <= SlotCount; s++)
            {
                if (before.IsEmpty(s) || OnBoardGroup(before.CardIn(s), catalogue) == 0 || IsEmpty(s) || HoldsCard(before.CardIn(s)))
                {
                    continue;
                }
                if (HoldsSameKind(before.CardIn(s), catalogue))
                {
                    // The change put another card of the same kind in (a Cirrus card for the VGA
                    // card): that card replaces it (IsaCardAttribute.OnlyOneKind).
                    continue;
                }
                PutBack(before, s, 0, catalogue, left);
            }
            return left;
        }

        /// <summary>
        /// Gets the machine arguments that give a machine its saved card list: what a host adds
        /// to the machine's other saved settings when it starts the machine.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="entries">
        /// The saved slots, or null when the machine's card list was never saved.
        /// </param>
        /// <param name="problems">
        /// Gets what could not be read, in plain words.
        /// </param>
        /// <returns>
        /// The arguments (<see cref="ToArgs"/>); empty when nothing is saved, so the machine keeps
        /// the cards it starts with.
        /// </returns>
        public static string[] ArgsForSaved(IIsaCardMachine machine, IReadOnlyList<IsaSlotEntry>? entries, List<string> problems)
        {
            return ArgsForSaved(machine, entries, 0, problems);
        }

        /// <summary>
        /// Gets the machine arguments that give a machine its saved card list of a given version.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="entries">
        /// The saved slots, or null when the machine's card list was never saved.
        /// </param>
        /// <param name="listVersion">
        /// The version saved with the list, or 0 for none (see
        /// <see cref="FromEntries(IIsaCardMachine, IReadOnlyList{IsaSlotEntry}, int, List{string})"/>).
        /// </param>
        /// <param name="problems">
        /// Gets what could not be read, in plain words.
        /// </param>
        /// <returns>
        /// The list version argument (<c>--isa-list=4</c>), so the machine takes the list exactly
        /// as it is now, then <see cref="ToArgs"/>; empty when nothing is saved, so the machine
        /// keeps the cards it starts with.
        /// </returns>
        public static string[] ArgsForSaved(IIsaCardMachine machine, IReadOnlyList<IsaSlotEntry>? entries, int listVersion, List<string> problems)
        {
            if (machine == null) throw new ArgumentNullException(nameof(machine));
            if (entries == null)
            {
                return Array.Empty<string>();
            }
            string[] args = FromEntries(machine, entries, listVersion, problems).ToArgs(machine.CardCatalogue);
            string[] all = new string[args.Length + 1];
            all[0] = ListVersionArg();
            Array.Copy(args, 0, all, 1, args.Length);
            return all;
        }

        /// <summary>
        /// Takes a machine's older settings that the card list replaces
        /// (<see cref="IIsaCardMachine.OptionsCoveredByCards"/>: for the PC/AT <c>serial-ports</c>,
        /// <c>adlib</c>, <c>ne2000</c> and the like) out of its saved settings, and turns them into
        /// cards in slots, once.
        /// </summary>
        /// <remarks>
        /// <para>Ronny's decision of 2026-11-18: the slots and the card in each are the only truth
        /// for what is fitted. A setting that put cards in or out beside the slot list is only read
        /// from settings saved before then, and never written again.</para>
        /// <para>When no card list was saved, the older settings become one: the machine's default
        /// list with those settings applied (<see cref="IIsaCardMachine.ApplyOldSettings"/>), of the
        /// version written now. What does not fit is left out and named in
        /// <paramref name="problems"/>. When a card list was saved, it already says what is fitted
        /// (it was always applied after the older settings and replaced them), so they are only
        /// dropped.</para>
        /// <para>The caller saves <paramref name="options"/> again without them, and the list this
        /// returns as the machine's card list, so it happens once.</para>
        /// </remarks>
        /// <param name="machine">
        /// The machine: the names of its older settings, its default list, and how the settings
        /// become cards.
        /// </param>
        /// <param name="options">
        /// The machine's saved settings; the older ones are removed from it.
        /// </param>
        /// <param name="savedList">
        /// The saved card list, or null when none was saved.
        /// </param>
        /// <param name="problems">
        /// Gets, in plain words, each older setting that was left out and why.
        /// </param>
        /// <returns>
        /// The card list made from the older settings, or null when there were none or a card list
        /// was saved (<see cref="HasOldSettings"/> says whether there were any).
        /// </returns>
        public static IsaCardSetup? TakeOldSettings(IIsaCardMachine machine, Dictionary<string, string> options, IReadOnlyList<IsaSlotEntry>? savedList, List<string> problems)
        {
            if (machine == null) throw new ArgumentNullException(nameof(machine));
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (problems == null) throw new ArgumentNullException(nameof(problems));
            Dictionary<string, string> old = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            IReadOnlyList<string> names = machine.OptionsCoveredByCards;
            for (int i = 0; i < names.Count; i++)
            {
                if (options.TryGetValue(names[i], out string? value))
                {
                    options.Remove(names[i]);
                    if (value != null)
                    {
                        old[names[i]] = value;
                    }
                }
            }
            if (old.Count == 0)
            {
                return null;
            }
            if (savedList != null)
            {
                // The network settings are not about which cards are fitted: the saved list does
                // not say them, so the network cards in it take them.
                TakeSavedNetwork(machine, old, savedList, problems);
                return null;
            }
            IsaCardSetup setup = machine.DefaultCardSetup();
            List<string> left = machine.ApplyOldSettings(setup, old);
            for (int i = 0; i < left.Count; i++)
            {
                problems.Add(left[i]);
            }
            setup.ListVersion = CurrentListVersion;
            setup.ForgetMoves();
            return setup;
        }

        /// <summary>
        /// Gets whether a machine's saved settings hold any of its older settings that the card
        /// list replaces (<see cref="IIsaCardMachine.OptionsCoveredByCards"/>).
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="options">
        /// The saved settings.
        /// </param>
        /// <returns>
        /// True when at least one is there.
        /// </returns>
        public static bool HasOldSettings(IIsaCardMachine machine, IReadOnlyDictionary<string, string> options)
        {
            if (machine == null) throw new ArgumentNullException(nameof(machine));
            if (options == null) throw new ArgumentNullException(nameof(options));
            IReadOnlyList<string> names = machine.OptionsCoveredByCards;
            for (int i = 0; i < names.Count; i++)
            {
                if (options.ContainsKey(names[i]))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Gets the first empty slot a card fits: one of the card's own width first (an 8-bit card
        /// in an 8-bit slot, so the 16-bit slots stay free for 16-bit cards), then any slot it
        /// fits, the lowest number first.
        /// </summary>
        /// <param name="info">
        /// The card type.
        /// </param>
        /// <returns>
        /// The slot's number, or 0 when no empty slot fits it.
        /// </returns>
        public int FindFreeSlot(IsaCardInfo info)
        {
            if (info == null) throw new ArgumentNullException(nameof(info));
            for (int s = 1; s <= SlotCount; s++)
            {
                if (IsEmpty(s) && SlotWidth(s) == info.Identity.Width)
                {
                    return s;
                }
            }
            for (int s = 1; s <= SlotCount; s++)
            {
                if (IsEmpty(s) && info.FitsSlot(SlotWidth(s)))
                {
                    return s;
                }
            }
            return 0;
        }

        /// <summary>
        /// Gets the lowest slot that holds a card with a given id and, when asked, a given jumper
        /// setting.
        /// </summary>
        /// <param name="cardId">
        /// The card's id.
        /// </param>
        /// <param name="jumper">
        /// A jumper's name, or null to take any card with that id.
        /// </param>
        /// <param name="value">
        /// The jumper's setting, when <paramref name="jumper"/> is given; a jumper the list sets
        /// nothing for is at its default setting.
        /// </param>
        /// <param name="catalogue">
        /// The cards the machine can build, for the jumper's default setting.
        /// </param>
        /// <returns>
        /// The slot's number, or 0 when no slot holds such a card.
        /// </returns>
        public int FindCard(string cardId, string? jumper, string? value, IsaCardCatalogue catalogue)
        {
            if (catalogue == null) throw new ArgumentNullException(nameof(catalogue));
            for (int s = 1; s <= SlotCount; s++)
            {
                if (!string.Equals(CardIn(s), cardId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (jumper == null)
                {
                    return s;
                }
                IsaJumperSettings? settings = SettingsIn(s, catalogue);
                if (settings != null && string.Equals(settings.Get(jumper), value, StringComparison.OrdinalIgnoreCase))
                {
                    return s;
                }
            }
            return 0;
        }

        /// <summary>
        /// Gets the width of a slot.
        /// </summary>
        /// <param name="slot">
        /// The slot's number, from 1.
        /// </param>
        /// <returns>
        /// Its width.
        /// </returns>
        public IsaSlotWidth SlotWidth(int slot) => _widths[Index(slot)];

        /// <summary>
        /// Gets the id of the card in a slot.
        /// </summary>
        /// <param name="slot">
        /// The slot's number, from 1.
        /// </param>
        /// <returns>
        /// The card's id, or an empty string when the slot is empty.
        /// </returns>
        public string CardIn(int slot) => _slots[Index(slot)].CardId;

        /// <summary>
        /// Gets whether a slot is empty.
        /// </summary>
        /// <param name="slot">
        /// The slot's number, from 1.
        /// </param>
        /// <returns>
        /// True when no card is in it.
        /// </returns>
        public bool IsEmpty(int slot) => _slots[Index(slot)].CardId.Length == 0;

        /// <summary>
        /// Gets the value set for one jumper of the card in a slot.
        /// </summary>
        /// <param name="slot">
        /// The slot's number, from 1.
        /// </param>
        /// <param name="jumper">
        /// The jumper's name.
        /// </param>
        /// <returns>
        /// The value, or null when the jumper is at its default setting.
        /// </returns>
        public string? JumperIn(int slot, string jumper)
        {
            SlotChoice choice = _slots[Index(slot)];
            int at = choice.FindJumper(jumper);
            return at < 0 ? null : choice.JumperValues[at];
        }

        /// <summary>
        /// Gets the jumper settings of the card in a slot: its default settings with the values
        /// this list sets.
        /// </summary>
        /// <param name="slot">
        /// The slot's number, from 1.
        /// </param>
        /// <param name="catalogue">
        /// The cards the machine can build.
        /// </param>
        /// <returns>
        /// The settings, or null when the slot is empty or holds a card the catalogue does not
        /// have.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// Thrown when a value set here is not one of the jumper's choices (only possible when it
        /// was set with <see cref="SetJumper"/> without being checked).
        /// </exception>
        public IsaJumperSettings? SettingsIn(int slot, IsaCardCatalogue catalogue)
        {
            if (catalogue == null) throw new ArgumentNullException(nameof(catalogue));
            SlotChoice choice = _slots[Index(slot)];
            if (choice.CardId.Length == 0)
            {
                return null;
            }
            IsaCardInfo? info = catalogue.Find(choice.CardId);
            if (info == null)
            {
                return null;
            }
            IsaJumperSettings settings = IsaJumperSettings.Defaults(info.CardType);
            for (int i = 0; i < choice.JumperNames.Count; i++)
            {
                settings.Set(choice.JumperNames[i], choice.JumperValues[i]);
            }
            return settings;
        }

        /// <summary>
        /// Gets what one serial port of the card in a slot is set to be connected to.
        /// </summary>
        /// <param name="slot">
        /// The slot's number, from 1.
        /// </param>
        /// <param name="port">
        /// The port's number on the card, from 1.
        /// </param>
        /// <returns>
        /// The connection text, or null when the port has the machine's default.
        /// </returns>
        public string? PortConnection(int slot, int port)
        {
            SlotChoice choice = _slots[Index(slot)];
            int at = choice.FindPort(port);
            return at < 0 ? null : choice.PortValues[at];
        }

        /// <summary>
        /// Gets the numbers of the serial ports of a slot's card that have a connection set.
        /// </summary>
        /// <param name="slot">
        /// The slot's number, from 1.
        /// </param>
        /// <returns>
        /// The port numbers, lowest first.
        /// </returns>
        public int[] PortsSet(int slot) => _slots[Index(slot)].PortNumbers.ToArray();

        /// <summary>
        /// Gets the names of a network card's own settings, as a card line and a saved list write
        /// them: what its network is, the adapter for pcap, and the ports forwarded with nat.
        /// </summary>
        public static IReadOnlyList<string> NetworkSettingNames => s_networkSettingNames;

        /// <summary>
        /// Gets one network setting of the card in a slot.
        /// </summary>
        /// <param name="slot">
        /// The slot's number, from 1.
        /// </param>
        /// <param name="name">
        /// The setting's name, one of <see cref="NetworkSettingNames"/>.
        /// </param>
        /// <returns>
        /// The setting as given, or null when the card has none of its own: it then follows the
        /// machine's own network setting.
        /// </returns>
        public string? NetworkSetting(int slot, string name) => _slots[Index(slot)].Network[NetworkIndex(name)];

        /// <summary>
        /// Gets whether the card in a slot has any network setting of its own.
        /// </summary>
        /// <param name="slot">
        /// The slot's number, from 1.
        /// </param>
        /// <returns>
        /// True when at least one is set.
        /// </returns>
        public bool HasNetworkSettings(int slot) => _slots[Index(slot)].HasNetwork;

        /// <summary>
        /// Sets one network setting of the card in a slot. The value is kept as given; the machine
        /// checks it when it fits the cards.
        /// </summary>
        /// <param name="slot">
        /// The slot's number, from 1.
        /// </param>
        /// <param name="name">
        /// The setting's name, one of <see cref="NetworkSettingNames"/>.
        /// </param>
        /// <param name="value">
        /// The value, for example <c>nat</c>; several port forwards are joined by <c>;</c> or are
        /// one on each line. Null or empty for no setting of its own.
        /// </param>
        public void SetNetworkSetting(int slot, string name, string? value)
        {
            SlotChoice choice = _slots[Index(slot)];
            int at = NetworkIndex(name);
            string text = (value ?? string.Empty).Replace("\r", string.Empty, StringComparison.Ordinal).Replace('\n', ';').Trim(' ', ';');
            string? wanted = text.Length == 0 ? null : text;
            if (wanted != null && _waitingSlot == slot)
            {
                // Set by hand on the card waiting for a move: it has its own settings now.
                _waitingSlot = 0;
            }
            choice.Network[at] = wanted;
        }

        /// <summary>
        /// Gives a machine's one set of network settings, from before each network card had its
        /// own, to the network cards of this list.
        /// </summary>
        /// <remarks>
        /// <para>A setting with a card named (<c>net-card</c>) goes to that card. With none named,
        /// what the network is and its adapter go to every network card, as the machine did; a
        /// network that only one card can have (one that waits on a port, or a TAP adapter) and the
        /// port forwards go to the first one. A card that has settings of its own keeps them.</para>
        /// </remarks>
        /// <param name="settings">
        /// The machine's settings by name: <c>net</c>, <c>net-device</c>, <c>net-forward</c> and
        /// <c>net-card</c>; others are not looked at.
        /// </param>
        /// <param name="catalogue">
        /// The cards the machine can build, for which of them are network cards.
        /// </param>
        /// <param name="left">
        /// Gets, in plain words, what fits no card.
        /// </param>
        public void TakeMachineNetwork(IReadOnlyDictionary<string, string> settings, IsaCardCatalogue catalogue, List<string> left)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            if (catalogue == null) throw new ArgumentNullException(nameof(catalogue));
            if (left == null) throw new ArgumentNullException(nameof(left));
            string[] values = new string[s_networkSettingNames.Length];
            bool any = false;
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = settings.TryGetValue(s_networkSettingNames[i], out string? value) && value != null ? value.Trim() : string.Empty;
                any |= values[i].Length > 0 && !(i == NetIndex && string.Equals(values[i], NoNetwork, StringComparison.OrdinalIgnoreCase));
            }
            if (!any)
            {
                return;
            }

            // The network cards, in slot order: the order the machine numbers them in.
            List<int> slots = new List<int>();
            for (int slot = 1; slot <= SlotCount; slot++)
            {
                IsaCardInfo? info = IsEmpty(slot) ? null : catalogue.Find(CardIn(slot));
                if (info != null && info.Identity.IsNetworkCard)
                {
                    slots.Add(slot);
                }
            }
            string card = settings.TryGetValue(NetCardSetting, out string? named) && named != null ? named.Trim() : string.Empty;
            string what = "The older network setting net=" + (values[NetIndex].Length == 0 ? NoNetwork : values[NetIndex]);
            if (slots.Count == 0)
            {
                left.Add(what + " was left out: no slot has a network card.");
                return;
            }
            if (card.Length > 0)
            {
                int only = FindNetworkCard(slots, card);
                if (only == 0)
                {
                    left.Add(what + " was left out: there is no network card '" + card + "'.");
                    return;
                }
                slots.Clear();
                slots.Add(only);
            }
            bool oneCardOnly = OnlyOneCardCanHave(values[NetIndex]);
            for (int i = 0; i < slots.Count; i++)
            {
                if (HasNetworkSettings(slots[i]))
                {
                    continue;
                }
                if (i > 0 && oneCardOnly)
                {
                    break;
                }
                for (int n = 0; n < values.Length; n++)
                {
                    if (i == 0 || n != ForwardIndex)
                    {
                        SetNetworkSetting(slots[i], s_networkSettingNames[n], values[n]);
                    }
                }
            }
        }

        /// <summary>
        /// Puts a card in a slot, or empties it. The same card as before keeps what it had. A card
        /// of the kind most recently taken out of another slot gets that card's jumpers and port
        /// settings back (a move); any other card starts at its default jumpers with its ports at
        /// the default.
        /// </summary>
        /// <remarks>
        /// What the card taken out of the slot had is kept as taken out (see <see cref="ClearSlot"/>).
        /// </remarks>
        /// <param name="slot">
        /// The slot's number, from 1.
        /// </param>
        /// <param name="cardId">
        /// The card's id; empty, or <see cref="EmptySlot"/>, to empty the slot.
        /// </param>
        public void SetCard(int slot, string cardId)
        {
            SlotChoice choice = _slots[Index(slot)];
            string id = (cardId ?? string.Empty).Trim();
            if (string.Equals(id, EmptySlot, StringComparison.OrdinalIgnoreCase))
            {
                id = string.Empty;
            }
            if (string.Equals(choice.CardId, id, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            TakeOut(slot);
            Fit(slot, id, CarryKind.All);
        }

        /// <summary>
        /// Empties a slot. What its card had is kept as taken out: a card of the same kind put in
        /// another slot later gets it back, or a card of that kind put in another slot by the
        /// change just before, with nothing set yet, gets it now (decision D5, a card moved to another slot).
        /// </summary>
        /// <param name="slot">
        /// The slot's number, from 1.
        /// </param>
        public void ClearSlot(int slot)
        {
            TakeOut(slot);
        }

        /// <summary>
        /// Sets one jumper of the card in a slot. The value is kept as given; reading the list
        /// from text or a saved file checks it against the card's choices first.
        /// </summary>
        /// <param name="slot">
        /// The slot's number, from 1.
        /// </param>
        /// <param name="jumper">
        /// The jumper's name.
        /// </param>
        /// <param name="value">
        /// One of the jumper's choices, or null to put the jumper back at its default setting.
        /// </param>
        public void SetJumper(int slot, string jumper, string? value)
        {
            if (string.IsNullOrWhiteSpace(jumper)) throw new ArgumentException("A jumper needs a name.", nameof(jumper));
            SlotChoice choice = _slots[Index(slot)];
            int at = choice.FindJumper(jumper);
            if (value == null)
            {
                if (at >= 0)
                {
                    choice.JumperNames.RemoveAt(at);
                    choice.JumperValues.RemoveAt(at);
                }
                return;
            }
            // A jumper set by hand is a change of its own, so no card waits for a move any more.
            _waitingSlot = 0;
            if (at >= 0)
            {
                choice.JumperValues[at] = value;
                return;
            }
            choice.JumperNames.Add(jumper);
            choice.JumperValues.Add(value);
        }

        /// <summary>
        /// Sets what one serial port of the card in a slot is connected to.
        /// </summary>
        /// <param name="slot">
        /// The slot's number, from 1.
        /// </param>
        /// <param name="port">
        /// The port's number on the card, from 1.
        /// </param>
        /// <param name="connection">
        /// The connection text (for example <c>tcp-server:2323</c>), or null for the machine's
        /// default.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="port"/> is below 1.
        /// </exception>
        public void SetPortConnection(int slot, int port, string? connection)
        {
            if (port < 1) throw new ArgumentOutOfRangeException(nameof(port), port, "Serial ports are numbered from 1.");
            SlotChoice choice = _slots[Index(slot)];
            int at = choice.FindPort(port);
            string? text = connection?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                if (at >= 0)
                {
                    choice.PortNumbers.RemoveAt(at);
                    choice.PortValues.RemoveAt(at);
                }
                return;
            }
            // A port set by hand on the card waiting for a move: it has its own settings now.
            // Ports of other cards written again (a window reading its editors) change nothing.
            if (_waitingSlot == slot)
            {
                _waitingSlot = 0;
            }
            if (at >= 0)
            {
                choice.PortValues[at] = text!;
                return;
            }
            // Kept in port order, so the text form and the saved file list them lowest first.
            int insert = 0;
            while (insert < choice.PortNumbers.Count && choice.PortNumbers[insert] < port)
            {
                insert++;
            }
            choice.PortNumbers.Insert(insert, port);
            choice.PortValues.Insert(insert, text!);
        }

        /// <summary>
        /// Makes a copy that can be changed without changing this list.
        /// </summary>
        /// <returns>
        /// The copy.
        /// </returns>
        public IsaCardSetup Clone()
        {
            IsaCardSetup copy = new IsaCardSetup(_widths);
            for (int i = 0; i < _slots.Length; i++)
            {
                copy._slots[i].CopyFrom(_slots[i]);
            }
            for (int i = 0; i < _takenOut.Count; i++)
            {
                SlotChoice taken = new SlotChoice();
                taken.CopyFrom(_takenOut[i]);
                copy._takenOut.Add(taken);
            }
            copy._waitingSlot = _waitingSlot;
            copy._waitingCarry = _waitingCarry;
            copy.ListVersion = ListVersion;
            return copy;
        }

        /// <summary>
        /// Forgets the cards taken out and the card waiting for the second half of a move, so the
        /// list as it stands is where moves start from. A list read from a saved file has nothing
        /// to forget; a host calls this on a list a machine built (its current or default cards)
        /// before a person edits it, so a card the machine put in last never takes the settings of
        /// the first card the person takes out.
        /// </summary>
        public void ForgetMoves()
        {
            _takenOut.Clear();
            _waitingSlot = 0;
        }

        /// <summary>
        /// Reads one card list argument into this list.
        /// </summary>
        /// <param name="arg">
        /// The argument, for example <c>--isa3=ne2000,io=320</c>, <c>--isa1=empty</c>,
        /// <c>--isa3.port1=tcp-server:2323</c> or the list version <c>--isa-list=4</c> (which
        /// sets <see cref="ListVersion"/>).
        /// </param>
        /// <param name="catalogue">
        /// The cards the machine can build.
        /// </param>
        /// <param name="error">
        /// Gets what is wrong in plain words, starting with the slot (<c>isa3: ...</c>), when the
        /// argument does not read.
        /// </param>
        /// <returns>
        /// True when the argument was read; false, with the list unchanged, when it was not.
        /// </returns>
        /// <remarks>
        /// A <c>--isaN=</c> argument sets the whole slot: the card, its jumpers (default settings
        /// for those not named) and its ports (the default for each, until a port line follows).
        /// What a port is connected to is checked by the machine, which knows its choices.
        /// </remarks>
        public bool TryApplyArg(string arg, IsaCardCatalogue catalogue, out string error)
        {
            if (catalogue == null) throw new ArgumentNullException(nameof(catalogue));
            error = string.Empty;
            if (arg == null)
            {
                error = "'' is not a card setting; those start with --isa and a slot number.";
                return false;
            }
            if (arg.StartsWith(ListVersionArgPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string text = arg.Substring(ListVersionArgPrefix.Length).Trim();
                if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int version) || version < 1 || version > CurrentListVersion)
                {
                    error = "isa-list: the card list version is a number from 1 to " + CurrentListVersion + ", not '" + text + "'.";
                    return false;
                }
                ListVersion = version;
                return true;
            }
            if (!IsSetupArg(arg))
            {
                error = "'" + arg + "' is not a card setting; those start with --isa and a slot number.";
                return false;
            }
            int at = ArgPrefix.Length;
            int slot = 0;
            while (at < arg.Length && arg[at] >= '0' && arg[at] <= '9' && slot < 1000)
            {
                slot = slot * 10 + (arg[at] - '0');
                at++;
            }
            string name = "isa" + slot.ToString(CultureInfo.InvariantCulture);
            if (slot < 1 || slot > SlotCount)
            {
                error = name + ": this machine has slots 1 to " + SlotCount + ".";
                return false;
            }
            if (at < arg.Length && arg[at] == '=')
            {
                return TryApplyCard(slot, name, arg.Substring(at + 1), catalogue, out error);
            }
            const string PortWord = ".port";
            if (string.Compare(arg, at, PortWord, 0, PortWord.Length, StringComparison.OrdinalIgnoreCase) == 0)
            {
                at += PortWord.Length;
                int port = 0;
                int digits = 0;
                while (at < arg.Length && arg[at] >= '0' && arg[at] <= '9' && port < 1000)
                {
                    port = port * 10 + (arg[at] - '0');
                    at++;
                    digits++;
                }
                if (digits == 0 || port < 1 || at >= arg.Length || arg[at] != '=')
                {
                    error = name + ": a serial port setting is written --" + name + ".portM=CONNECTION, with M the port's number on the card from 1.";
                    return false;
                }
                string connection = arg.Substring(at + 1).Trim();
                if (connection.Length == 0)
                {
                    error = name + ".port" + port.ToString(CultureInfo.InvariantCulture) + ": say what the port is connected to (" +
                        "terminal, tcp-server:PORT, tcp-client:HOST:PORT, modem:PORT, isp, isp-slip, mouse or none).";
                    return false;
                }
                if (IsEmpty(slot))
                {
                    error = name + ".port" + port.ToString(CultureInfo.InvariantCulture) + ": slot " + slot + " is empty, so it has no serial port. Put a card in it first (--" + name + "=CARD).";
                    return false;
                }
                SetPortConnection(slot, port, connection);
                return true;
            }
            for (int n = 0; n < s_networkSettingNames.Length; n++)
            {
                string setting = s_networkSettingNames[n];
                if (at + 1 + setting.Length >= arg.Length || arg[at] != '.' || arg[at + 1 + setting.Length] != '='
                    || string.Compare(arg, at + 1, setting, 0, setting.Length, StringComparison.OrdinalIgnoreCase) != 0)
                {
                    continue;
                }
                IsaCardInfo? card = IsEmpty(slot) ? null : catalogue.Find(CardIn(slot));
                if (card == null || !card.Identity.IsNetworkCard)
                {
                    error = name + "." + setting + ": " + (card == null ? "slot " + slot + " is empty. Put a network card in it first (--" + name + "=CARD)."
                        : "the " + CardName(card) + " in slot " + slot + " is not a network card.");
                    return false;
                }
                string value = arg.Substring(at + setting.Length + 2).Trim();
                string? before = NetworkSetting(slot, setting);
                // Each port forward line adds a rule; an empty one takes them all out.
                SetNetworkSetting(slot, setting, n == ForwardIndex && value.Length > 0 && before != null ? before + ";" + value : value);
                return true;
            }
            error = name + ": write --" + name + "=CARD[,JUMPER=VALUE...], --" + name + "=empty, --" + name + ".portM=CONNECTION, or on a network card --"
                + name + ".net=NETWORK, --" + name + ".net-device=ADAPTER or --" + name + ".net-forward=RULE.";
            return false;
        }

        /// <summary>
        /// Writes the whole list as machine arguments: one <c>--isaN=</c> per slot (empty ones as
        /// <c>--isaN=empty</c>), each followed by its port lines. Jumpers at their default setting
        /// are left out.
        /// </summary>
        /// <param name="catalogue">
        /// The cards the machine can build, for their default settings and jumper order.
        /// </param>
        /// <returns>
        /// The arguments, slot 1 first.
        /// </returns>
        public string[] ToArgs(IsaCardCatalogue catalogue)
        {
            if (catalogue == null) throw new ArgumentNullException(nameof(catalogue));
            List<string> args = new List<string>();
            for (int i = 0; i < _slots.Length; i++)
            {
                int slot = i + 1;
                string prefix = ArgPrefix + slot.ToString(CultureInfo.InvariantCulture);
                SlotChoice choice = _slots[i];
                if (choice.CardId.Length == 0)
                {
                    args.Add(prefix + "=" + EmptySlot);
                    continue;
                }
                StringBuilder text = new StringBuilder(prefix).Append('=').Append(choice.CardId);
                IsaCardInfo? info = catalogue.Find(choice.CardId);
                if (info != null)
                {
                    // The card's own order, so the same list always gives the same text.
                    for (int j = 0; j < info.Jumpers.Length; j++)
                    {
                        IsaJumperAttribute jumper = info.Jumpers[j];
                        int at = choice.FindJumper(jumper.Name);
                        if (at >= 0 && !string.Equals(choice.JumperValues[at], jumper.Default, StringComparison.OrdinalIgnoreCase))
                        {
                            text.Append(',').Append(jumper.Name).Append('=').Append(choice.JumperValues[at]);
                        }
                    }
                }
                args.Add(text.ToString());
                for (int p = 0; p < choice.PortNumbers.Count; p++)
                {
                    args.Add(prefix + ".port" + choice.PortNumbers[p].ToString(CultureInfo.InvariantCulture) + "=" + choice.PortValues[p]);
                }
                for (int n = 0; n < choice.Network.Length; n++)
                {
                    if (choice.Network[n] == null)
                    {
                        continue;
                    }
                    // One line for each port forward, as they are written by hand.
                    string[] values = n == ForwardIndex ? choice.Network[n]!.Split(';') : new[] { choice.Network[n]! };
                    for (int v = 0; v < values.Length; v++)
                    {
                        if (values[v].Trim().Length > 0) args.Add(prefix + "." + s_networkSettingNames[n] + "=" + values[v].Trim());
                    }
                }
            }
            return args.ToArray();
        }

        /// <summary>
        /// Writes the list as one line of an .ini startup script that starts the machine with
        /// these cards.
        /// </summary>
        /// <param name="machineId">
        /// The machine's catalogue id (for example <c>pcat486</c>).
        /// </param>
        /// <param name="catalogue">
        /// The cards the machine can build.
        /// </param>
        /// <returns>
        /// For example <c>machine.start pcat486 --args "--isa-list=4 --isa1=serial --isa2=empty ..."</c>:
        /// the list version first (<see cref="CurrentListVersion"/>), so the machine keeps the
        /// list exactly as written, then <see cref="ToArgs"/>.
        /// </returns>
        public string ToIniLine(string machineId, IsaCardCatalogue catalogue)
        {
            // Written by the shared start line, the same one the settings window's .ini page uses.
            string[] cards = ToArgs(catalogue);
            string[] args = new string[cards.Length + 1];
            args[0] = ListVersionArg();
            Array.Copy(cards, 0, args, 1, cards.Length);
            return RetroCore.Abstractions.Machines.MachineStartLine.Build(machineId, args);
        }

        /// <summary>
        /// Gets the list version argument of the form written now.
        /// </summary>
        /// <returns>
        /// <c>--isa-list=4</c>.
        /// </returns>
        public static string ListVersionArg()
        {
            return ListVersionArgPrefix + CurrentListVersion.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Writes the list in the shape a machine's settings file keeps it: one entry per fitted
        /// slot, jumpers at their default setting left out.
        /// </summary>
        /// <param name="catalogue">
        /// The cards the machine can build, for their default settings.
        /// </param>
        /// <returns>
        /// The entries, slot order; empty when every slot is empty.
        /// </returns>
        public List<IsaSlotEntry> ToEntries(IsaCardCatalogue catalogue)
        {
            if (catalogue == null) throw new ArgumentNullException(nameof(catalogue));
            List<IsaSlotEntry> entries = new List<IsaSlotEntry>();
            for (int i = 0; i < _slots.Length; i++)
            {
                SlotChoice choice = _slots[i];
                if (choice.CardId.Length == 0)
                {
                    continue;
                }
                IsaSlotEntry entry = new IsaSlotEntry { Slot = i + 1, Card = choice.CardId };
                IsaCardInfo? info = catalogue.Find(choice.CardId);
                for (int j = 0; j < choice.JumperNames.Count; j++)
                {
                    IsaJumperAttribute? jumper = info == null ? null : FindJumper(info, choice.JumperNames[j]);
                    if (jumper != null && string.Equals(choice.JumperValues[j], jumper.Default, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    entry.Jumpers ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    entry.Jumpers[jumper != null ? jumper.Name : choice.JumperNames[j]] = choice.JumperValues[j];
                }
                for (int p = 0; p < choice.PortNumbers.Count; p++)
                {
                    entry.Ports ??= new Dictionary<string, string>();
                    entry.Ports[choice.PortNumbers[p].ToString(CultureInfo.InvariantCulture)] = choice.PortValues[p];
                }
                entry.Network = NetworkOf(choice);
                entries.Add(entry);
            }
            return entries;
        }

        /// <summary>
        /// Finds everything about the list worth a warning, in plain words: a card the machine
        /// cannot build, a 16-bit card in an 8-bit slot, a jumper that asks for a line the card's
        /// connector does not carry, a setting for a serial port the card does not have, and two
        /// cards that claim the same port, address, interrupt line or DMA channel.
        /// </summary>
        /// <param name="catalogue">
        /// The cards the machine can build.
        /// </param>
        /// <param name="resolver">
        /// Finds a card of each type to ask what it claims.
        /// </param>
        /// <returns>
        /// The warnings, slot by slot, clashes last; empty when there is nothing to say.
        /// </returns>
        public List<IsaSetupWarning> FindWarnings(IsaCardCatalogue catalogue, IsaCardResolver resolver)
        {
            if (catalogue == null) throw new ArgumentNullException(nameof(catalogue));
            if (resolver == null) throw new ArgumentNullException(nameof(resolver));
            List<IsaSetupWarning> warnings = new List<IsaSetupWarning>();
            List<IsaCardPlan> plans = new List<IsaCardPlan>();
            for (int i = 0; i < _slots.Length; i++)
            {
                int slot = i + 1;
                SlotChoice choice = _slots[i];
                if (choice.CardId.Length == 0)
                {
                    continue;
                }
                IsaCardInfo? info = catalogue.Find(choice.CardId);
                IIsaCard? card = info == null ? null : resolver(info.Identity.Id);
                if (info == null || card == null)
                {
                    warnings.Add(new IsaSetupWarning(slot, 0,
                        "Slot " + slot + ": this machine cannot build a card called '" + choice.CardId + "', so the slot stays empty."));
                    continue;
                }
                string cardName = CardName(info);
                if (!info.FitsSlot(_widths[i]))
                {
                    warnings.Add(new IsaSetupWarning(slot, 0,
                        "Slot " + slot + " is an 8-bit slot and the " + cardName + " is a 16-bit card. A 16-bit card in an 8-bit slot is not emulated, so the machine leaves the slot empty."));
                    continue;
                }
                IsaJumperSettings? settings = SettingsIn(slot, catalogue);
                IsaResources resources = card.GetResources(settings!);
                bool usable = true;
                for (int r = 0; r < resources.Count; r++)
                {
                    IsaResource resource = resources[r];
                    if ((resource.Kind == IsaResourceKind.Irq && !IsaBus.CarriesIrq((int)resource.First, info.Identity.Width))
                        || (resource.Kind == IsaResourceKind.Dma && !IsaBus.CarriesDma((int)resource.First, info.Identity.Width)))
                    {
                        warnings.Add(new IsaSetupWarning(slot, 0,
                            "Slot " + slot + ": the " + cardName + " is set to " + resource.Describe() + ", which its " + (int)info.Identity.Width +
                            "-bit connector does not carry, so the machine leaves the slot empty."));
                        usable = false;
                    }
                }
                if (!usable)
                {
                    continue;
                }
                plans.Add(new IsaCardPlan(slot, cardName, resources));
                int portCount = card.GetSerialPorts(settings!).Count;
                for (int p = 0; p < choice.PortNumbers.Count; p++)
                {
                    if (choice.PortNumbers[p] > portCount)
                    {
                        warnings.Add(new IsaSetupWarning(slot, 0,
                            "Slot " + slot + ": the " + cardName + " has " + PortsText(portCount) + ", so the setting for serial port " +
                            choice.PortNumbers[p] + " is not used."));
                    }
                }
            }
            List<IsaClash> clashes = IsaClash.Find(plans);
            for (int c = 0; c < clashes.Count; c++)
            {
                warnings.Add(new IsaSetupWarning(clashes[c].First.SlotNumber, clashes[c].Second.SlotNumber, clashes[c].Description));
            }
            return warnings;
        }

        /// <summary>
        /// Gets every serial port of every card in the list, slot by slot: the rows of the
        /// "Serial ports" list (decision D6).
        /// </summary>
        /// <param name="catalogue">
        /// The cards the machine can build.
        /// </param>
        /// <param name="resolver">
        /// Finds a card of each type to ask for its ports.
        /// </param>
        /// <returns>
        /// The ports; a card the machine cannot fit (an unknown card, a 16-bit card in an 8-bit
        /// slot) gives none.
        /// </returns>
        public List<IsaPlannedSerialPort> SerialPorts(IsaCardCatalogue catalogue, IsaCardResolver resolver)
        {
            if (catalogue == null) throw new ArgumentNullException(nameof(catalogue));
            if (resolver == null) throw new ArgumentNullException(nameof(resolver));
            List<IsaPlannedSerialPort> rows = new List<IsaPlannedSerialPort>();
            for (int i = 0; i < _slots.Length; i++)
            {
                int slot = i + 1;
                SlotChoice choice = _slots[i];
                if (choice.CardId.Length == 0)
                {
                    continue;
                }
                IsaCardInfo? info = catalogue.Find(choice.CardId);
                IIsaCard? card = info == null ? null : resolver(info.Identity.Id);
                if (info == null || card == null || !info.FitsSlot(_widths[i]))
                {
                    continue;
                }
                IReadOnlyList<IsaSerialPort> ports = card.GetSerialPorts(SettingsIn(slot, catalogue)!);
                for (int p = 0; p < ports.Count; p++)
                {
                    rows.Add(new IsaPlannedSerialPort(slot, CardName(info), ports[p].Number, ports[p].GuestName, PortConnection(slot, ports[p].Number)));
                }
            }
            return rows;
        }

        /// <summary>
        /// Gets a card's name as a person knows it, or its class name when it has none.
        /// </summary>
        /// <param name="info">
        /// The card type.
        /// </param>
        /// <returns>
        /// The name.
        /// </returns>
        public static string CardName(IsaCardInfo info)
        {
            if (info == null) throw new ArgumentNullException(nameof(info));
            return info.Identity.Name.Length > 0 ? info.Identity.Name : info.CardType.Name;
        }

        /// <summary>
        /// Gets the text a dropdown shows for one jumper choice: the card's own words for it when
        /// it has some, else the value, with <c>h</c> after a hexadecimal one (<c>300h</c>).
        /// </summary>
        /// <param name="jumper">
        /// The jumper.
        /// </param>
        /// <param name="choice">
        /// One of its choices.
        /// </param>
        /// <returns>
        /// The text.
        /// </returns>
        public static string ChoiceText(IsaJumperAttribute jumper, string choice)
        {
            if (jumper == null) throw new ArgumentNullException(nameof(jumper));
            string label = jumper.GetChoiceLabel(choice);
            if (!string.Equals(label, choice, StringComparison.Ordinal))
            {
                return label;
            }
            return jumper.Hex ? choice.ToUpperInvariant() + "h" : choice;
        }

        /// <summary>
        /// Gets the setting a machine's default card list gives one jumper of a card: the value in
        /// the same slot when the default list has that card there, else the value of the first
        /// slot of the default list that has the card, else the card's factory setting.
        /// </summary>
        /// <remarks>
        /// A card always has its own factory setting (the jumper's
        /// <see cref="IsaJumperAttribute.Default"/>); a machine's default list may set a jumper
        /// differently where the machine needs it, for example the PC/AT fits its NE2000 on IRQ 2
        /// so it does not clash with COM2 on IRQ 3 (Ronny's decision of 2026-11-16). A window and
        /// the <c>isa.slots</c> command show both, so the factory setting and the machine's choice
        /// are never mixed up.
        /// </remarks>
        /// <param name="machineDefaults">
        /// The machine's default card list (<see cref="IIsaCardMachine.DefaultCardSetup"/>).
        /// </param>
        /// <param name="catalogue">
        /// The cards the machine can build.
        /// </param>
        /// <param name="slot">
        /// The slot the card is in, from 1.
        /// </param>
        /// <param name="cardId">
        /// The card's id.
        /// </param>
        /// <param name="jumper">
        /// The jumper.
        /// </param>
        /// <returns>
        /// The machine's default value for the jumper.
        /// </returns>
        public static string MachineDefaultJumper(IsaCardSetup machineDefaults, IsaCardCatalogue catalogue, int slot, string cardId, IsaJumperAttribute jumper)
        {
            if (machineDefaults == null) throw new ArgumentNullException(nameof(machineDefaults));
            if (catalogue == null) throw new ArgumentNullException(nameof(catalogue));
            if (jumper == null) throw new ArgumentNullException(nameof(jumper));
            int from = 0;
            if (slot >= 1 && slot <= machineDefaults.SlotCount
                && string.Equals(machineDefaults.CardIn(slot), cardId, StringComparison.OrdinalIgnoreCase))
            {
                from = slot;
            }
            for (int s = 1; from == 0 && s <= machineDefaults.SlotCount; s++)
            {
                if (string.Equals(machineDefaults.CardIn(s), cardId, StringComparison.OrdinalIgnoreCase))
                {
                    from = s;
                }
            }
            if (from == 0)
            {
                return jumper.Default;
            }
            IsaJumperSettings? settings = machineDefaults.SettingsIn(from, catalogue);
            return settings == null ? jumper.Default : settings.Get(jumper.Name);
        }

        // Reads the card part of an argument (after "--isaN=") into a slot.
        private bool TryApplyCard(int slot, string name, string value, IsaCardCatalogue catalogue, out string error)
        {
            error = string.Empty;
            string[] parts = value.Split(',');
            string id = parts[0].Trim();
            if (id.Length == 0)
            {
                error = name + ": say which card goes in slot " + slot + " (" + CardIds(catalogue) + "), or empty.";
                return false;
            }
            if (string.Equals(id, EmptySlot, StringComparison.OrdinalIgnoreCase))
            {
                if (parts.Length > 1)
                {
                    error = name + ": an empty slot has no jumpers.";
                    return false;
                }
                ClearSlot(slot);
                return true;
            }
            IsaCardInfo? info = catalogue.Find(id);
            if (info == null)
            {
                error = name + ": there is no card called '" + id + "'. The cards are " + CardIds(catalogue) + ".";
                return false;
            }
            // Check every jumper before changing anything, so a bad one leaves the slot as it was.
            string[] names = new string[parts.Length - 1];
            string[] values = new string[parts.Length - 1];
            for (int i = 1; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                int eq = part.IndexOf('=');
                if (eq <= 0)
                {
                    error = name + ": '" + part + "' should be JUMPER=VALUE, for example " + ExampleJumper(info) + ".";
                    return false;
                }
                if (!TryCanonicalJumper(info, part.Substring(0, eq).Trim(), part.Substring(eq + 1).Trim(), out IsaJumperAttribute? jumper, out string canonical, out string jumperError))
                {
                    error = name + ": " + jumperError;
                    return false;
                }
                names[i - 1] = jumper!.Name;
                values[i - 1] = canonical;
            }
            // The line sets the whole slot: what the slot's own card had is dropped, not kept as
            // taken out. A card of a kind taken out of another slot gets that card's port settings
            // (a move, decision D5); its jumpers are what the line says.
            SlotChoice choice = _slots[slot - 1];
            choice.Clear();
            Fit(slot, info.Identity.Id, CarryKind.PortsOnly);
            choice.ClearJumpers();
            int waitingSlot = _waitingSlot;
            for (int i = 0; i < names.Length; i++)
            {
                SetJumper(slot, names[i], values[i]);
            }
            // SetJumper marks the slot as set by hand; a card this line fitted with no port
            // settings still takes those of a card of its kind taken out by a later line.
            _waitingSlot = waitingSlot;
            return true;
        }

        // Finds a jumper of a card by name and the choice a value names, written as the card writes it.
        private static bool TryCanonicalJumper(IsaCardInfo info, string name, string value, out IsaJumperAttribute? jumper, out string canonical, out string error)
        {
            canonical = string.Empty;
            error = string.Empty;
            jumper = FindJumper(info, name);
            if (jumper == null)
            {
                string[] names = new string[info.Jumpers.Length];
                for (int i = 0; i < names.Length; i++)
                {
                    names[i] = info.Jumpers[i].Name;
                }
                error = "the " + CardName(info) + " has no jumper '" + name + "'" +
                    (names.Length > 0 ? "; its jumpers are " + string.Join(", ", names) + "." : "; it has no jumpers.");
                return false;
            }
            string wanted = value;
            // A hexadecimal choice may be written with an h after it (320h), as the card's manual does.
            if (jumper.Hex && wanted.EndsWith("h", StringComparison.OrdinalIgnoreCase))
            {
                wanted = wanted.Substring(0, wanted.Length - 1);
            }
            string[] choices = jumper.GetChoices();
            for (int i = 0; i < choices.Length; i++)
            {
                if (string.Equals(choices[i], wanted, StringComparison.OrdinalIgnoreCase))
                {
                    canonical = choices[i];
                    return true;
                }
            }
            error = "jumper '" + jumper.Name + "' (" + jumper.Label + ") of the " + CardName(info) + " can be " + string.Join(", ", choices) + ", not '" + value + "'.";
            return false;
        }

        // A card's jumper by name, or null.
        private static IsaJumperAttribute? FindJumper(IsaCardInfo info, string name)
        {
            for (int i = 0; i < info.Jumpers.Length; i++)
            {
                if (string.Equals(info.Jumpers[i].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return info.Jumpers[i];
                }
            }
            return null;
        }

        // An example jumper setting of a card, for an error message.
        private static string ExampleJumper(IsaCardInfo info)
        {
            if (info.Jumpers.Length == 0)
            {
                return "(this card has no jumpers)";
            }
            return info.Jumpers[0].Name + "=" + info.Jumpers[0].Default;
        }

        // The ids of every card in the catalogue, for an error message.
        private static string CardIds(IsaCardCatalogue catalogue)
        {
            string[] ids = new string[catalogue.Count];
            for (int i = 0; i < ids.Length; i++)
            {
                ids[i] = catalogue[i].Identity.Id;
            }
            return string.Join(", ", ids);
        }

        // "1 serial port" or "N serial ports" ("no serial port" for none).
        private static string PortsText(int count)
        {
            if (count == 0) return "no serial port";
            return count == 1 ? "1 serial port" : count + " serial ports";
        }

        // Takes the card out of a slot. What it had goes to a card of the same kind put in
        // another slot by the change just before, with nothing set yet (the second half of a move done in that order), or
        // else is kept as taken out for the next card of its kind put in. A card with nothing
        // set leaves nothing to keep.
        private void TakeOut(int slot)
        {
            SlotChoice choice = _slots[Index(slot)];
            int waitingSlot = _waitingSlot;
            _waitingSlot = 0;
            if (choice.CardId.Length != 0 && (choice.JumperNames.Count > 0 || choice.PortNumbers.Count > 0 || choice.HasNetwork))
            {
                SlotChoice? waiting = waitingSlot == 0 || waitingSlot == slot ? null : _slots[waitingSlot - 1];
                if (waiting != null && string.Equals(waiting.CardId, choice.CardId, StringComparison.Ordinal))
                {
                    waiting.TakeSettings(choice, _waitingCarry);
                }
                else
                {
                    SlotChoice taken = new SlotChoice();
                    taken.CopyFrom(choice);
                    _takenOut.Add(taken);
                }
            }
            choice.Clear();
        }

        // For a card that was on the board when a list of this list's version was written
        // (IsaCardAttribute.WasOnBoard, and NamedFromListVersion above this list's version; a
        // list with no version is version 1): the version from which on lists name it, which
        // groups the cards that became cards together. 0 for every other card.
        private int OnBoardGroup(string cardId, IsaCardCatalogue catalogue)
        {
            IsaCardInfo? info = catalogue.Find(cardId);
            if (info == null || !info.Identity.WasOnBoard)
            {
                return 0;
            }
            int version = ListVersion < 1 ? 1 : ListVersion;
            return info.Identity.NamedFromListVersion > version ? info.Identity.NamedFromListVersion : 0;
        }

        // True when some slot of this list holds a card of an on-board group (OnBoardGroup).
        private bool HoldsGroup(int group, IsaCardCatalogue catalogue)
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i].CardId.Length != 0 && OnBoardGroup(_slots[i].CardId, catalogue) == group)
                {
                    return true;
                }
            }
            return false;
        }

        // True when some slot of this list holds another card of the kind a machine takes only one
        // of (IsaCardAttribute.OnlyOneKind) that this card is; false for a card of no such kind.
        private bool HoldsSameKind(string cardId, IsaCardCatalogue catalogue)
        {
            IsaCardInfo? info = catalogue.Find(cardId);
            if (info == null || info.Identity.OnlyOneKind.Length == 0)
            {
                return false;
            }
            for (int i = 0; i < _slots.Length; i++)
            {
                string other = _slots[i].CardId;
                if (other.Length == 0 || string.Equals(other, cardId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                IsaCardInfo? otherInfo = catalogue.Find(other);
                if (otherInfo != null && string.Equals(otherInfo.Identity.OnlyOneKind, info.Identity.OnlyOneKind, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        // True when some slot of this list holds a card with this id.
        private bool HoldsCard(string cardId)
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                if (string.Equals(_slots[i].CardId, cardId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        // Puts the card that source has in sourceSlot into this list, with its jumpers: in
        // preferredSlot when that is a slot of this list, empty and wide enough, else in the first
        // free slot it fits (its own width first, as IsaBus.FindFreeSlot does). When no slot is
        // free, says so in left.
        private void PutBack(IsaCardSetup source, int sourceSlot, int preferredSlot, IsaCardCatalogue catalogue, List<string> left)
        {
            string cardId = source.CardIn(sourceSlot);
            IsaCardInfo? info = catalogue.Find(cardId);
            if (info == null)
            {
                return;
            }
            int slot = 0;
            if (preferredSlot >= 1 && preferredSlot <= SlotCount && IsEmpty(preferredSlot) && info.FitsSlot(SlotWidth(preferredSlot)))
            {
                slot = preferredSlot;
            }
            if (slot == 0)
            {
                slot = FindFreeSlot(info);
            }
            if (slot == 0)
            {
                left.Add("The " + CardName(info) + " was part of the board before card lists named it, and no slot is free for it, so it is left out.");
                return;
            }
            SetCard(slot, info.Identity.Id);
            for (int j = 0; j < info.Jumpers.Length; j++)
            {
                string name = info.Jumpers[j].Name;
                SetJumper(slot, name, source.JumperIn(sourceSlot, name));
            }
        }

        // Puts a card in an empty slot: with the settings of the card of its kind most recently
        // taken out, or with nothing set and waiting for them.
        private void Fit(int slot, string id, CarryKind carry)
        {
            SlotChoice choice = _slots[slot - 1];
            _waitingSlot = 0;
            choice.Clear();
            choice.CardId = id.ToLowerInvariant();
            if (choice.CardId.Length == 0)
            {
                return;
            }
            for (int i = _takenOut.Count - 1; i >= 0; i--)
            {
                if (string.Equals(_takenOut[i].CardId, choice.CardId, StringComparison.Ordinal))
                {
                    choice.TakeSettings(_takenOut[i], carry);
                    _takenOut.RemoveAt(i);
                    return;
                }
            }
            _waitingSlot = slot;
            _waitingCarry = carry;
        }

        // The array index of a slot number, or an exception naming the slots there are.
        private int Index(int slot)
        {
            if (slot < 1 || slot > _widths.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(slot), slot, "The board has slots 1 to " + _widths.Length + ".");
            }
            return slot - 1;
        }

        // The network settings a card has, as entries of the saved list; null when it has none.
        private static Dictionary<string, string>? NetworkOf(SlotChoice choice)
        {
            Dictionary<string, string>? network = null;
            for (int n = 0; n < choice.Network.Length; n++)
            {
                if (choice.Network[n] == null) continue;
                network ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                network[s_networkSettingNames[n]] = choice.Network[n]!;
            }
            return network;
        }

        // Gives the machine's one set of network settings to the network cards of a saved list,
        // in the saved entries themselves.
        private static void TakeSavedNetwork(IIsaCardMachine machine, Dictionary<string, string> old, IReadOnlyList<IsaSlotEntry> savedList, List<string> problems)
        {
            // What is wrong with the list itself is said when the machine is given the list.
            IsaCardSetup setup = FromEntries(machine.DefaultCardSetup()._widths, savedList, machine.CardCatalogue, new List<string>());
            setup.TakeMachineNetwork(old, machine.CardCatalogue, problems);
            for (int e = 0; e < savedList.Count; e++)
            {
                IsaSlotEntry? entry = savedList[e];
                if (entry != null && entry.Slot >= 1 && entry.Slot <= setup.SlotCount && setup.HasNetworkSettings(entry.Slot))
                {
                    entry.Network = NetworkOf(setup._slots[entry.Slot - 1]);
                }
            }
        }

        // The slot of the network card a net-card setting names: its number among the network
        // cards (1 is the first), or its card id when only one has it; 0 for none.
        private int FindNetworkCard(List<int> slots, string card)
        {
            if (int.TryParse(card, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number >= 1 && number <= slots.Count)
            {
                return slots[number - 1];
            }
            int found = 0;
            for (int i = 0; i < slots.Count; i++)
            {
                if (!string.Equals(CardIn(slots[i]), card, StringComparison.OrdinalIgnoreCase)) continue;
                if (found != 0) return 0;
                found = slots[i];
            }
            return found;
        }

        // True for a network that two cards of one machine cannot both have: waiting on a port,
        // or a TAP adapter.
        private static bool OnlyOneCardCanHave(string net)
        {
            return net.StartsWith("listen", StringComparison.OrdinalIgnoreCase) || net.StartsWith("tcp-listen", StringComparison.OrdinalIgnoreCase)
                || net.StartsWith("hub", StringComparison.OrdinalIgnoreCase) || net.StartsWith("tap:", StringComparison.OrdinalIgnoreCase);
        }

        // The place of a network setting's name in the list of names, or -1.
        private static int FindNetworkSetting(string name)
        {
            for (int i = 0; i < s_networkSettingNames.Length; i++)
            {
                if (string.Equals(s_networkSettingNames[i], name, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        private static int NetworkIndex(string name)
        {
            int at = FindNetworkSetting(name);
            if (at < 0) throw new ArgumentException("'" + name + "' is not a network setting of a card.", nameof(name));
            return at;
        }

        // What the list holds for one slot. Parallel lists instead of dictionaries, so they are
        // walked with plain loops and keep their order.
        private sealed class SlotChoice
        {
            public string CardId { get; set; } = string.Empty;

            public List<string> JumperNames { get; } = new List<string>();

            public List<string> JumperValues { get; } = new List<string>();

            public List<int> PortNumbers { get; } = new List<int>();

            public List<string> PortValues { get; } = new List<string>();

            // The network settings in the order of s_networkSettingNames; null = not set.
            public string?[] Network { get; } = new string?[s_networkSettingNames.Length];

            public bool HasNetwork
            {
                get
                {
                    for (int i = 0; i < Network.Length; i++)
                    {
                        if (Network[i] != null) return true;
                    }
                    return false;
                }
            }

            public void Clear()
            {
                CardId = string.Empty;
                ClearJumpers();
                Array.Clear(Network);
                PortNumbers.Clear();
                PortValues.Clear();
            }

            public void ClearJumpers()
            {
                JumperNames.Clear();
                JumperValues.Clear();
            }

            // Takes over the settings of a card of the same kind taken out of another slot.
            public void TakeSettings(SlotChoice from, CarryKind carry)
            {
                if (carry == CarryKind.All)
                {
                    ClearJumpers();
                    JumperNames.AddRange(from.JumperNames);
                    JumperValues.AddRange(from.JumperValues);
                }
                PortNumbers.Clear();
                PortValues.Clear();
                PortNumbers.AddRange(from.PortNumbers);
                PortValues.AddRange(from.PortValues);
                from.Network.CopyTo(Network, 0);
            }

            public void CopyFrom(SlotChoice other)
            {
                Clear();
                CardId = other.CardId;
                JumperNames.AddRange(other.JumperNames);
                JumperValues.AddRange(other.JumperValues);
                PortNumbers.AddRange(other.PortNumbers);
                PortValues.AddRange(other.PortValues);
                other.Network.CopyTo(Network, 0);
            }

            public int FindJumper(string name)
            {
                for (int i = 0; i < JumperNames.Count; i++)
                {
                    if (string.Equals(JumperNames[i], name, StringComparison.OrdinalIgnoreCase)) return i;
                }
                return -1;
            }

            public int FindPort(int port)
            {
                for (int i = 0; i < PortNumbers.Count; i++)
                {
                    if (PortNumbers[i] == port) return i;
                }
                return -1;
            }
        }

        // What a card put in a slot takes over from a card of its kind taken out of another one.
        private enum CarryKind
        {
            // Nothing: the card has its own settings.
            None,

            // The jumpers and the serial port settings (a move in the configuration window).
            All,

            // The serial port settings only; the jumpers are what a --isaN= line says.
            PortsOnly,
        }
    }
}
