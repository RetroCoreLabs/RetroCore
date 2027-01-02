//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.Text;
using RetroCore.Abstractions.Storage;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// The keys of the cassette deck as commands, for every machine that has one: <c>tape.play</c>, <c>tape.stop</c>,
    /// <c>tape.record</c>, <c>tape.rewind</c>, <c>tape.end</c>, <c>tape.seek</c> and <c>tape.status</c>.
    /// </summary>
    /// <remarks>
    /// The commands work the same deck as the tape row of the storage window
    /// (<see cref="ITapeDeckMachine.GetTapeTransport"/>), so the console, a script and the MCP server can do what the
    /// window does. They run on the machine's thread: a key changes the tape the machine is playing. Putting a tape
    /// in and taking it out are <c>machine.mount</c> and <c>machine.unmount</c>.
    /// </remarks>
    [CommandModule(Name = "tape", Category = CommandCategories.Media, Description = "Cassette deck of the attached machine: play, stop, record, rewind, wind to the end, move to a time or a named place, and how it stands.")]
    public sealed class TapeCommandModule
    {
        private const string SlotHelp = "Storage slot of the deck, as machine.slots shows it (default: the first cassette deck of the machine).";
        private const string UnitHelp = "Unit in the slot (default 0). Only used with --slot.";

        private readonly IMachineSession? _session;

        /// <summary>
        /// Makes the module with no host: every command then says that no machine is attached.
        /// </summary>
        public TapeCommandModule()
        {
            _session = null;
        }

        /// <summary>
        /// Makes the module for a host.
        /// </summary>
        /// <param name="session">
        /// The host's machine session, from which the attached machine is taken.
        /// </param>
        public TapeCommandModule(IMachineSession session)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
        }

        /// <summary>
        /// Presses the play key.
        /// </summary>
        /// <param name="slot">
        /// The storage slot of the deck; empty for the first deck.
        /// </param>
        /// <param name="unit">
        /// The unit in the slot.
        /// </param>
        /// <param name="ctx">
        /// Where the answer goes.
        /// </param>
        [Command("tape.play", Description = "Press the play key of the cassette deck. On a machine that switches the motor of its recorder (Dragon, Color Computer) the tape then runs while the computer has the motor on; on the others it runs at once.", RequiresMachineThread = true)]
        public void Play(
            [Opt(Name = "slot", Description = SlotHelp)] string slot,
            [Opt(Name = "unit", Description = UnitHelp)] string unit,
            ICommandContext ctx)
        {
            if (!TryGetDeck(ctx, "tape.play", slot, unit, out ITapeTransport deck, out string where)) return;
            if (deck.State == TapeDeckState.NoTape)
            {
                ctx.Output.WriteError("tape.play: there is no tape in the deck. Put one in with machine.mount.");
                return;
            }
            deck.Play();
            ctx.Output.WriteLine(Line(deck, where));
        }

        /// <summary>
        /// Presses the stop key.
        /// </summary>
        /// <param name="slot">
        /// The storage slot of the deck; empty for the first deck.
        /// </param>
        /// <param name="unit">
        /// The unit in the slot.
        /// </param>
        /// <param name="ctx">
        /// Where the answer goes.
        /// </param>
        [Command("tape.stop", Description = "Press the stop key of the cassette deck: the tape stands still where it is, and stays so when it is moved, until tape.play.", RequiresMachineThread = true)]
        public void Stop(
            [Opt(Name = "slot", Description = SlotHelp)] string slot,
            [Opt(Name = "unit", Description = UnitHelp)] string unit,
            ICommandContext ctx)
        {
            if (!TryGetDeck(ctx, "tape.stop", slot, unit, out ITapeTransport deck, out string where)) return;
            deck.Stop();
            ctx.Output.WriteLine(Line(deck, where));
        }

        /// <summary>
        /// Presses the record key, on a deck that has one.
        /// </summary>
        /// <param name="slot">
        /// The storage slot of the deck; empty for the first deck.
        /// </param>
        /// <param name="unit">
        /// The unit in the slot.
        /// </param>
        /// <param name="ctx">
        /// Where the answer goes.
        /// </param>
        [Command("tape.record", Description = "Press the record key of the cassette deck. A deck that records by itself, or cannot record the tape that is in it, says so and why.", RequiresMachineThread = true)]
        public void Record(
            [Opt(Name = "slot", Description = SlotHelp)] string slot,
            [Opt(Name = "unit", Description = UnitHelp)] string unit,
            ICommandContext ctx)
        {
            if (!TryGetDeck(ctx, "tape.record", slot, unit, out ITapeTransport deck, out string where)) return;
            string note = deck.Note;
            switch (deck.RecordMode)
            {
                case TapeRecordMode.Key:
                    deck.Record();
                    ctx.Output.WriteLine(Line(deck, where));
                    return;
                case TapeRecordMode.ByItself:
                    ctx.Output.WriteLine("tape.record: this deck has no record key, it records by itself." + (note.Length > 0 ? " " + note : string.Empty));
                    return;
                default:
                    ctx.Output.WriteError("tape.record: this deck cannot record now." + (note.Length > 0 ? " " + note : string.Empty));
                    return;
            }
        }

        /// <summary>
        /// Winds the tape back to its start.
        /// </summary>
        /// <param name="slot">
        /// The storage slot of the deck; empty for the first deck.
        /// </param>
        /// <param name="unit">
        /// The unit in the slot.
        /// </param>
        /// <param name="ctx">
        /// Where the answer goes.
        /// </param>
        [Command("tape.rewind", Description = "Wind the tape back to its start. The keys stay as they are: a tape that played plays from the start, a tape that was stopped with tape.stop stays stopped.", RequiresMachineThread = true)]
        public void Rewind(
            [Opt(Name = "slot", Description = SlotHelp)] string slot,
            [Opt(Name = "unit", Description = UnitHelp)] string unit,
            ICommandContext ctx)
        {
            if (!TryGetDeck(ctx, "tape.rewind", slot, unit, out ITapeTransport deck, out string where)) return;
            deck.Rewind();
            ctx.Output.WriteLine(Line(deck, where));
        }

        /// <summary>
        /// Winds the tape to its end.
        /// </summary>
        /// <param name="slot">
        /// The storage slot of the deck; empty for the first deck.
        /// </param>
        /// <param name="unit">
        /// The unit in the slot.
        /// </param>
        /// <param name="ctx">
        /// Where the answer goes.
        /// </param>
        [Command("tape.end", Description = "Wind the tape to its end, for example to record after what is on it.", RequiresMachineThread = true)]
        public void End(
            [Opt(Name = "slot", Description = SlotHelp)] string slot,
            [Opt(Name = "unit", Description = UnitHelp)] string unit,
            ICommandContext ctx)
        {
            if (!TryGetDeck(ctx, "tape.end", slot, unit, out ITapeTransport deck, out string where)) return;
            deck.WindToEnd();
            ctx.Output.WriteLine(Line(deck, where));
        }

        /// <summary>
        /// Moves the tape to a time or to a named place.
        /// </summary>
        /// <param name="where">
        /// A time, or the name of a named place; empty with <paramref name="place"/>.
        /// </param>
        /// <param name="place">
        /// The number of a named place, 1 for the first; empty for none.
        /// </param>
        /// <param name="slot">
        /// The storage slot of the deck; empty for the first deck.
        /// </param>
        /// <param name="unit">
        /// The unit in the slot.
        /// </param>
        /// <param name="ctx">
        /// Where the answer goes.
        /// </param>
        [Command("tape.seek", Description = "Move the tape: tape.seek 90 or tape.seek 1:30 goes to a time in seconds or minutes:seconds; tape.seek \"Level 2\" goes to the place with that name (the start of a name is enough); tape.seek --place 2 goes to the second named place of tape.status. The keys stay as they are.", RequiresMachineThread = true)]
        public void Seek(
            [Arg(Name = "where", Description = "Seconds (90), minutes:seconds (1:30), or the name of a named place.")] string where,
            [Opt(Name = "place", Description = "The number of a named place, as tape.status lists them (1 is the first). Use it in place of <where>.")] string place,
            [Opt(Name = "slot", Description = SlotHelp)] string slot,
            [Opt(Name = "unit", Description = UnitHelp)] string unit,
            ICommandContext ctx)
        {
            if (!TryGetDeck(ctx, "tape.seek", slot, unit, out ITapeTransport deck, out string deckPlace)) return;
            bool hasWhere = !string.IsNullOrWhiteSpace(where);
            bool hasPlace = !string.IsNullOrWhiteSpace(place);
            if (hasWhere == hasPlace)
            {
                ctx.Output.WriteError("tape.seek: give a time (90 or 1:30) or the name of a named place, or --place with its number. One of them, not both.");
                return;
            }

            if (hasPlace)
            {
                int count = deck.BlockCount;
                if (!int.TryParse(place.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number < 1 || number > count)
                {
                    ctx.Output.WriteError(count == 0
                        ? "tape.seek: this tape has no named places."
                        : "tape.seek: --place is a number from 1 to " + count.ToString(CultureInfo.InvariantCulture) + ", as tape.status lists them. Got '" + place + "'.");
                    return;
                }

                deck.SeekBlock(number - 1);
                ctx.Output.WriteLine(Line(deck, deckPlace));
                return;
            }

            string wanted = where.Trim();
            if (TapeDecks.TryReadTime(wanted, out double seconds))
            {
                deck.SeekSeconds(seconds);
                ctx.Output.WriteLine(Line(deck, deckPlace));
                return;
            }

            if (deck.BlockCount == 0)
            {
                ctx.Output.WriteError("tape.seek: '" + wanted + "' is not a time, and this tape has no named places. Give seconds (90) or minutes:seconds (1:30).");
                return;
            }

            if (!TapeDecks.TryFindBlock(deck, wanted, out int index))
            {
                ctx.Output.WriteError("tape.seek: the tape has no place '" + wanted + "'. tape.status lists the "
                    + deck.BlockCount.ToString(CultureInfo.InvariantCulture) + " it has.");
                return;
            }

            deck.SeekBlock(index);
            ctx.Output.WriteLine(Line(deck, deckPlace));
        }

        /// <summary>
        /// Says how the deck stands.
        /// </summary>
        /// <param name="slot">
        /// The storage slot of the deck; empty for the first deck.
        /// </param>
        /// <param name="unit">
        /// The unit in the slot.
        /// </param>
        /// <param name="ctx">
        /// Where the answer goes.
        /// </param>
        [Command("tape.status", Description = "Say how the cassette deck stands: what it is doing, where the tape is and how long it is, whether the computer switches its motor, how it records, and the named places of the tape with their times.", RequiresMachineThread = true)]
        public void Status(
            [Opt(Name = "slot", Description = SlotHelp)] string slot,
            [Opt(Name = "unit", Description = UnitHelp)] string unit,
            ICommandContext ctx)
        {
            if (!TryGetDeck(ctx, "tape.status", slot, unit, out ITapeTransport deck, out string where)) return;
            ctx.Output.WriteLine(Line(deck, where));
            ctx.Output.WriteLine(deck.MotorControlled
                ? "  Motor: the computer switches it. The tape runs while a key is down and the computer has the motor on."
                : "  Motor: the computer does not switch it. The tape runs while the play key is down.");
            switch (deck.RecordMode)
            {
                case TapeRecordMode.Key:
                    ctx.Output.WriteLine("  Record: with the record key (tape.record).");
                    break;
                case TapeRecordMode.ByItself:
                    ctx.Output.WriteLine("  Record: by itself, no key.");
                    break;
                default:
                    ctx.Output.WriteLine("  Record: not now.");
                    break;
            }

            if (deck is ITapeDeck bytes)
            {
                ctx.Output.WriteLine("  Bytes: " + bytes.Position.ToString(CultureInfo.InvariantCulture) + " of "
                    + bytes.Length.ToString(CultureInfo.InvariantCulture) + " of the tape file.");
            }

            string note = deck.Note;
            if (note.Length > 0) ctx.Output.WriteLine("  " + note);

            int count = deck.BlockCount;
            for (int i = 0; i < count; i++)
            {
                TapeBlockInfo block = deck.GetBlock(i);
                ctx.Output.WriteLine("  place " + (i + 1).ToString(CultureInfo.InvariantCulture) + "  " + TapeDecks.TimeText(block.StartSeconds) + "  " + block.Name);
            }
        }

        // One line that says how a deck stands, for the answer of every command.
        private static string Line(ITapeTransport deck, string where)
        {
            TapeDeckState state = deck.State;
            StringBuilder line = new StringBuilder();
            line.Append("tape (").Append(where).Append("): ").Append(TapeDecks.StateText(state));
            if (state != TapeDeckState.NoTape)
            {
                line.Append(", ").Append(TapeDecks.CounterText(deck));
                string name = deck.CurrentBlockName;
                if (name.Length > 0) line.Append(", at \"").Append(name).Append('"');
            }
            line.Append('.');
            return line.ToString();
        }

        // Finds the deck a command is for, and says why when there is none.
        private bool TryGetDeck(ICommandContext ctx, string command, string slot, string unit, out ITapeTransport deck, out string where)
        {
            deck = null!;
            where = string.Empty;
            if (_session == null || !_session.IsAttached || _session.Current == null)
            {
                ctx.Output.WriteError(command + ": no machine attached. Use 'machine.start <id>' first.");
                return false;
            }

            int unitNumber = 0;
            if (!string.IsNullOrWhiteSpace(unit)
                && (!int.TryParse(unit, NumberStyles.None, CultureInfo.InvariantCulture, out unitNumber)))
            {
                ctx.Output.WriteError(command + ": --unit must be a number, 0 or more. Got '" + unit + "'.");
                return false;
            }

            if (!TapeDecks.TryFind(_session.Current, slot, unitNumber, out ITapeTransport? found, out string foundSlot, out int foundUnit, out string problem)
                || found == null)
            {
                ctx.Output.WriteError(command + ": " + problem);
                return false;
            }

            deck = found;
            where = "slot " + foundSlot + (foundUnit != 0 ? " unit " + foundUnit.ToString(CultureInfo.InvariantCulture) : string.Empty);
            return true;
        }
    }
}
