//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Machines.Base
{
    /// <summary>One of those on a bus, the computer first, in words for a window.</summary>
    public sealed class BusMemberCard
    {
        private static readonly string[] NoLines = System.Array.Empty<string>();

        /// <summary>Makes a card.</summary>
        /// <param name="number">Its number on the bus; -1 for the computer.</param>
        /// <param name="kind">What sort of thing it is.</param>
        /// <param name="title">Its name.</param>
        public BusMemberCard(int number, BusMemberKind kind, string title)
        {
            Number = number;
            Kind = kind;
            Title = title;
        }

        /// <summary>Gets its number on the bus; -1 for the computer.</summary>
        public int Number { get; }

        /// <summary>Gets what sort of thing it is.</summary>
        public BusMemberKind Kind { get; }

        /// <summary>Gets its name.</summary>
        public string Title { get; }

        /// <summary>Gets what more is known of it, e.g. the disk in it; may be empty.</summary>
        public string Detail { get; private init; } = string.Empty;

        /// <summary>Gets what it does now.</summary>
        public string State { get; private init; } = string.Empty;

        /// <summary>Gets what its mechanism does, e.g. the track the head is on; may be empty.</summary>
        public string Mechanism { get; private init; } = string.Empty;

        /// <summary>Gets what went wrong the last time; empty for nothing.</summary>
        public string Error { get; private init; } = string.Empty;

        /// <summary>Gets the lines it pulls now, for a bus that says so.</summary>
        public IReadOnlyList<string> Holds { get; private init; } = NoLines;

        /// <summary>Gets whether it takes part in what goes on now.</summary>
        public bool IsBusy { get; private init; }

        /// <summary>Reads those on a bus. Call it under the engine's lock.</summary>
        /// <param name="machine">The machine.</param>
        /// <param name="bus">The bus.</param>
        /// <param name="into">Is emptied and filled; empty for a bus that does not tell.</param>
        public static void Read(MachineBase machine, in DebugBusEntry bus, List<BusMemberCard> into)
        {
            into.Clear();
            if (bus.Trace is IBusMemberSource source)
            {
                List<BusMember> members = new List<BusMember>();
                source.ReadMembers(members);
                for (int i = 0; i < members.Count; i++)
                {
                    BusMember member = members[i];
                    into.Add(new BusMemberCard(member.Number, member.Kind, member.Name) { Detail = member.Detail, State = member.State, IsBusy = member.IsBusy });
                }
                return;
            }
            if (bus.Kind != BusKind.Iec || bus.Trace == null)
            {
                return;
            }
            List<IecDeviceCard> cards = new List<IecDeviceCard>();
            IecDeviceCard.Read(machine, bus.Trace, cards);
            for (int i = 0; i < cards.Count; i++)
            {
                IecDeviceCard card = cards[i];
                BusMemberKind kind = card.Member < 0 ? BusMemberKind.Computer : card.IsPrinter ? BusMemberKind.Printer : BusMemberKind.Disk;
                into.Add(new BusMemberCard(card.Member, kind, card.Title)
                {
                    Detail = card.Detail,
                    State = card.State,
                    Mechanism = card.Mechanism,
                    Error = card.Error,
                    Holds = card.Holds.Length == 0 ? NoLines : card.Holds.Split(", "),
                    IsBusy = card.State.StartsWith("busy", System.StringComparison.Ordinal),
                });
            }
        }

        /// <summary>Everything known of it in one text.</summary>
        /// <returns>The text.</returns>
        public override string ToString()
        {
            string text = Title;
            if (Detail.Length > 0) text += ". " + Detail;
            if (State.Length > 0) text += ". " + State;
            if (Mechanism.Length > 0) text += ". " + Mechanism;
            if (Holds.Count > 0) text += ". Pulls " + string.Join(", ", Holds);
            if (Error.Length > 0) text += ". ERROR, " + Error;
            return text;
        }
    }
}
