//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
using System.Collections.Generic;

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>What sort of thing is on a bus, for the picture that is drawn of it.</summary>
    public enum BusMemberKind
    {
        /// <summary>None of the others, or not known.</summary>
        Other,

        /// <summary>The computer.</summary>
        Computer,

        /// <summary>A hard disk or a floppy disk drive.</summary>
        Disk,

        /// <summary>A tape drive.</summary>
        Tape,

        /// <summary>A CD-ROM drive.</summary>
        CdRom,

        /// <summary>A printer.</summary>
        Printer,

        /// <summary>A card in a slot.</summary>
        Card,
    }

    /// <summary>One computer or device on a bus, as a card in the bus window shows it.</summary>
    public readonly struct BusMember
    {
        /// <summary>Builds a member.</summary>
        /// <param name="number">Its number on the bus; -1 for the computer.</param>
        /// <param name="name">Its name, e.g. <c>Disk 3</c>.</param>
        /// <param name="detail">What it is, e.g. its maker and type; empty when that is not known.</param>
        /// <param name="state">What it does now, in words.</param>
        /// <param name="isBusy">Whether it takes part in a transfer now.</param>
        public BusMember(int number, string name, string detail, string state, bool isBusy)
        {
            Number = number;
            Name = name;
            Detail = detail;
            State = state;
            IsBusy = isBusy;
        }

        /// <summary>Gets the number on the bus; -1 for the computer.</summary>
        public int Number { get; }

        /// <summary>Gets the name.</summary>
        public string Name { get; }

        /// <summary>Gets what it is; empty when that is not known.</summary>
        public string Detail { get; }

        /// <summary>Gets what it does now.</summary>
        public string State { get; }

        /// <summary>Gets whether it takes part in a transfer now.</summary>
        public bool IsBusy { get; }

        /// <summary>Gets what sort of thing it is.</summary>
        public BusMemberKind Kind { get; init; }
    }

    /// <summary>
    /// A bus that can say who is on it. A device that is only known from the traffic is there once it was
    /// seen in the recording. Call from the machine thread or under the emulation engine's lock.
    /// </summary>
    public interface IBusMemberSource
    {
        /// <summary>Gives the computer first and then the devices, by number.</summary>
        /// <param name="into">Is emptied and filled.</param>
        void ReadMembers(List<BusMember> into);
    }
}
