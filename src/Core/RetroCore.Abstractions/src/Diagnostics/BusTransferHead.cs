//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>How a transfer stands.</summary>
    public enum BusTransferState
    {
        /// <summary>It is not over.</summary>
        GoingOn,

        /// <summary>It ended as it should.</summary>
        Done,

        /// <summary>It ended otherwise, for a reason that is no fault: an empty drive, a number nobody has.</summary>
        Note,

        /// <summary>It went wrong.</summary>
        Problem,
    }

    /// <summary>One transfer as <see cref="BusTransferStore"/> keeps it: numbers only, no words.</summary>
    public struct BusTransferHead
    {
        /// <summary>Its number.</summary>
        public int Id;

        /// <summary>Goes up with every change, so that a reader knows when its words are out of date.</summary>
        public int Version;

        /// <summary>The device it is with; -1 for none.</summary>
        public int Member;

        /// <summary>What kind of work it is, as the bus numbers it.</summary>
        public int Work;

        /// <summary>The first block it is about; -1 for none.</summary>
        public long Block;

        /// <summary>How many blocks; -1 when it is not about blocks.</summary>
        public long Blocks;

        /// <summary>A number the bus gives a meaning to.</summary>
        public long Extra;

        /// <summary>Another number the bus gives a meaning to.</summary>
        public long Extra2;

        /// <summary>How it ended, as the bus numbers it.</summary>
        public int Result;

        /// <summary>Why it ended so, as the bus numbers it; -1 when it is not known.</summary>
        public int Cause;

        /// <summary>How it stands.</summary>
        public BusTransferState State;

        /// <summary>The number of the first trace record.</summary>
        public long FirstRecord;

        /// <summary>The number of the last trace record so far.</summary>
        public long LastRecord;

        /// <summary>The time of the first record.</summary>
        public ulong Start;

        /// <summary>The time of the last record so far.</summary>
        public ulong End;

        /// <summary>How many bytes of data went to the device.</summary>
        public long BytesToDevice;

        /// <summary>How many bytes of data came from the device.</summary>
        public long BytesFromDevice;

        /// <summary>How many steps are kept.</summary>
        public int Steps;

        /// <summary>How many steps were not kept because there were too many.</summary>
        public int StepsNotKept;
    }

    /// <summary>One step of a transfer as <see cref="BusTransferStore"/> keeps it.</summary>
    public struct BusTransferMark
    {
        /// <summary>What happened, as the bus numbers it.</summary>
        public int Code;

        /// <summary>Who did it; -1 for the computer.</summary>
        public int Member;

        /// <summary>A value that goes with it.</summary>
        public int Value;

        /// <summary>The number of its first trace record.</summary>
        public long Record;

        /// <summary>The number of its last trace record.</summary>
        public long LastRecord;

        /// <summary>The time of its first record.</summary>
        public ulong Start;

        /// <summary>The time of its last record.</summary>
        public ulong End;

        /// <summary>Where its bytes start, counted from the first byte ever kept.</summary>
        public long BytesAt;

        /// <summary>How many bytes it has.</summary>
        public int Bytes;

        /// <summary>Whether the bytes are data, and not a command or an answer.</summary>
        public bool IsData;
    }
}
