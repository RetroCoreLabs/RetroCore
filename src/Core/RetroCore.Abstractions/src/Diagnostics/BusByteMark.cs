//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>A record of a bus trace read as a byte, for a picture of the lines with the bytes above.</summary>
    public readonly struct BusByteMark
    {
        /// <summary>The member when the record does not say which device sent the byte.</summary>
        public const int UnknownMember = int.MinValue;

        /// <summary>Builds a mark.</summary>
        /// <param name="time">When the byte was complete, in the trace's clock.</param>
        /// <param name="value">The byte.</param>
        /// <param name="member">Who sent it; -1 for the computer, <see cref="UnknownMember"/> when the record does not say.</param>
        /// <param name="name">What the byte is, for a command; empty for data.</param>
        /// <param name="linesNotMoved">
        /// The lines, one bit each, that a real transfer of this byte would have moved and that did not
        /// move here because the byte was handed over whole; 0 for a byte that went over the lines.
        /// </param>
        public BusByteMark(ulong time, byte value, int member, string name, uint linesNotMoved)
        {
            Time = time;
            Value = value;
            Member = member;
            Name = name;
            LinesNotMoved = linesNotMoved;
        }

        /// <summary>Gets when the byte was complete.</summary>
        public ulong Time { get; }

        /// <summary>Gets the byte.</summary>
        public byte Value { get; }

        /// <summary>Gets who sent it; -1 for the computer.</summary>
        public int Member { get; }

        /// <summary>Gets what the byte is, for a command; empty for data.</summary>
        public string Name { get; }

        /// <summary>Gets the lines that did not move because the byte was handed over whole.</summary>
        public uint LinesNotMoved { get; }
    }
}
