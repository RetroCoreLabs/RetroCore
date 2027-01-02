//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;

namespace RetroCore.Abstractions.Storage
{
    /// <summary>
    /// What the storage window and the <c>tape.*</c> commands share: finding the deck of a machine, and the words and
    /// numbers a deck is shown with.
    /// </summary>
    /// <remarks>
    /// Kept in one place so a deck reads the same in the window, in the console and over the MCP server.
    /// </remarks>
    public static class TapeDecks
    {
        /// <summary>
        /// Finds a cassette deck of a machine.
        /// </summary>
        /// <param name="machine">
        /// The machine, or null for none.
        /// </param>
        /// <param name="slotId">
        /// The storage slot of the deck; null or empty for the first deck the machine has.
        /// </param>
        /// <param name="unit">
        /// The unit in the slot. Not used when <paramref name="slotId"/> is empty.
        /// </param>
        /// <param name="deck">
        /// The deck; null when none was found.
        /// </param>
        /// <param name="foundSlot">
        /// The slot the deck is in; empty when none was found.
        /// </param>
        /// <param name="foundUnit">
        /// The unit the deck is in.
        /// </param>
        /// <param name="problem">
        /// Why no deck was found, in plain words; empty when one was.
        /// </param>
        /// <returns>
        /// True when a deck was found.
        /// </returns>
        public static bool TryFind(
            object? machine, string? slotId, int unit, out ITapeTransport? deck, out string foundSlot, out int foundUnit, out string problem)
        {
            deck = null;
            foundSlot = string.Empty;
            foundUnit = 0;
            if (machine is not ITapeDeckMachine tapes)
            {
                problem = "This machine has no cassette deck.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(slotId))
            {
                deck = tapes.GetTapeTransport(slotId.Trim(), unit);
                if (deck == null)
                {
                    problem = "There is no cassette deck in slot '" + slotId.Trim() + "', unit "
                        + unit.ToString(CultureInfo.InvariantCulture) + ".";
                    return false;
                }

                foundSlot = slotId.Trim();
                foundUnit = unit;
                problem = string.Empty;
                return true;
            }

            if (machine is IStorageMountable mountable)
            {
                IReadOnlyList<StorageSlotDescriptor> slots = mountable.GetStorageSlots();
                for (int s = 0; s < slots.Count; s++)
                {
                    int units = slots[s].MaxUnits > 0 ? slots[s].MaxUnits : 1;
                    for (int u = 0; u < units; u++)
                    {
                        deck = tapes.GetTapeTransport(slots[s].SlotId, u);
                        if (deck != null)
                        {
                            foundSlot = slots[s].SlotId;
                            foundUnit = u;
                            problem = string.Empty;
                            return true;
                        }
                    }
                }
            }

            problem = "This machine has no cassette deck.";
            return false;
        }

        /// <summary>
        /// Writes a time of tape as minutes and seconds.
        /// </summary>
        /// <param name="seconds">
        /// The time in seconds. Parts of a second are cut off; a value below 0 or not a number is taken as 0.
        /// </param>
        /// <returns>
        /// For example <c>1:05</c>.
        /// </returns>
        public static string TimeText(double seconds)
        {
            long whole = seconds > 0 && !double.IsInfinity(seconds) ? (long)seconds : 0;
            return (whole / 60).ToString(CultureInfo.InvariantCulture) + ":" + (whole % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Reads a time of tape that a person typed.
        /// </summary>
        /// <param name="text">
        /// Seconds (<c>90</c>, <c>90.5</c>) or minutes and seconds (<c>1:30</c>).
        /// </param>
        /// <param name="seconds">
        /// The time in seconds; 0 when the text is not a time.
        /// </param>
        /// <returns>
        /// True when the text is a time of 0 or more.
        /// </returns>
        public static bool TryReadTime(string? text, out double seconds)
        {
            seconds = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string trimmed = text.Trim();
            int colon = trimmed.IndexOf(':');
            if (colon < 0)
            {
                return double.TryParse(trimmed, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out seconds)
                    && seconds >= 0 && !double.IsInfinity(seconds);
            }

            if (!int.TryParse(trimmed.AsSpan(0, colon), NumberStyles.None, CultureInfo.InvariantCulture, out int minutes)) return false;
            if (!double.TryParse(trimmed.AsSpan(colon + 1), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double rest)) return false;
            if (rest < 0 || rest >= 60) return false;
            seconds = (minutes * 60.0) + rest;
            return true;
        }

        /// <summary>
        /// Writes the counter of a deck: where the tape stands and how long it is.
        /// </summary>
        /// <param name="deck">
        /// The deck.
        /// </param>
        /// <returns>
        /// For example <c>0:08 / 0:37</c>.
        /// </returns>
        public static string CounterText(ITapeTransport deck)
        {
            ArgumentNullException.ThrowIfNull(deck);
            return TimeText(deck.PositionSeconds) + " / " + TimeText(deck.LengthSeconds);
        }

        /// <summary>
        /// Says in words what a deck is doing.
        /// </summary>
        /// <param name="state">
        /// The state of the deck.
        /// </param>
        /// <returns>
        /// For example <c>Playing</c>.
        /// </returns>
        public static string StateText(TapeDeckState state)
        {
            switch (state)
            {
                case TapeDeckState.NoTape:
                    return "No tape";
                case TapeDeckState.Waiting:
                    return "Ready, the computer starts the tape";
                case TapeDeckState.Playing:
                    return "Playing";
                case TapeDeckState.Recording:
                    return "Recording";
                case TapeDeckState.AtEnd:
                    return "At the end";
                default:
                    return "Stopped";
            }
        }

        /// <summary>
        /// Finds a named place of a tape by what a person typed: its number in the list, counted from 1, or its name.
        /// </summary>
        /// <param name="deck">
        /// The deck. Its list of blocks is read, so this is called on the machine's thread.
        /// </param>
        /// <param name="text">
        /// A number, a whole name, or the start of a name. Upper and lower case are the same.
        /// </param>
        /// <param name="index">
        /// The number of the place for <see cref="ITapeTransport.SeekBlock"/>; -1 when none fits.
        /// </param>
        /// <returns>
        /// True when a place was found.
        /// </returns>
        public static bool TryFindBlock(ITapeTransport deck, string? text, out int index)
        {
            ArgumentNullException.ThrowIfNull(deck);
            index = -1;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string wanted = text.Trim();
            int count = deck.BlockCount;
            if (int.TryParse(wanted, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
            {
                if (number < 1 || number > count) return false;
                index = number - 1;
                return true;
            }

            int startsWith = -1;
            for (int i = 0; i < count; i++)
            {
                string name = deck.GetBlock(i).Name.Trim();
                if (string.Equals(name, wanted, StringComparison.OrdinalIgnoreCase))
                {
                    index = i;
                    return true;
                }

                if (startsWith < 0 && name.StartsWith(wanted, StringComparison.OrdinalIgnoreCase)) startsWith = i;
            }

            index = startsWith;
            return startsWith >= 0;
        }
    }
}
