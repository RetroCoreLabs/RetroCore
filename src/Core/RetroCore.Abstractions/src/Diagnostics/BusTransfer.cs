//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>
    /// One piece of work a bus did, in the words a user would use for it: a LOAD, a SAVE, a disk
    /// command, a printed line, a SCSI read. A bus's own class groups its trace records into these
    /// (<see cref="IBusTransferSource"/>); the commands, the MCP tools and the windows show them.
    /// </summary>
    public sealed class BusTransfer
    {
        private readonly List<BusTransferStep> _steps = new List<BusTransferStep>();

        /// <summary>Builds a transfer that starts now and is not finished.</summary>
        /// <param name="id">Its number in the bus's list, from 1.</param>
        /// <param name="firstRecord">The number of the trace record it starts with.</param>
        /// <param name="time">The time of that record.</param>
        public BusTransfer(int id, long firstRecord, ulong time)
        {
            Id = id;
            FirstRecord = firstRecord;
            LastRecord = firstRecord;
            Start = time;
            End = time;
        }

        /// <summary>Gets the number in the bus's list, from 1. It stays the same while the list grows.</summary>
        public int Id { get; }

        /// <summary>Gets or sets what it is, e.g. <c>LOAD "GAME" from drive 8</c>.</summary>
        public string What { get; set; } = string.Empty;

        /// <summary>Gets or sets the device it is with, as the bus numbers its members; -1 when there is none.</summary>
        public int Member { get; set; } = -1;

        /// <summary>Gets or sets the channel on that device; -1 on a bus or in a transfer without one.</summary>
        public int Channel { get; set; } = -1;

        /// <summary>Gets or sets how many bytes of data went to the device.</summary>
        public long BytesToDevice { get; set; }

        /// <summary>Gets or sets how many bytes of data came from the device.</summary>
        public long BytesFromDevice { get; set; }

        /// <summary>Gets the time of the first record, in the trace's clock.</summary>
        public ulong Start { get; }

        /// <summary>Gets or sets the time of the last record so far.</summary>
        public ulong End { get; set; }

        /// <summary>Gets the number of the first trace record.</summary>
        public long FirstRecord { get; }

        /// <summary>Gets or sets the number of the last trace record so far.</summary>
        public long LastRecord { get; set; }

        /// <summary>Gets or sets the way it went, e.g. <c>fast serial</c>.</summary>
        public string How { get; set; } = string.Empty;

        /// <summary>Gets or sets how it ended in words, e.g. <c>OK</c>; empty while it goes on.</summary>
        public string Result { get; set; } = string.Empty;

        /// <summary>Gets or sets whether it is over.</summary>
        public bool IsFinished { get; set; }

        /// <summary>Gets or sets whether it went wrong.</summary>
        public bool IsFailed { get; set; }

        /// <summary>Gets or sets whether it ended otherwise than wished for a reason that is no fault, e.g. no disc in the drive.</summary>
        public bool IsNote { get; set; }

        /// <summary>Gets or sets why it went wrong, or why <see cref="IsNote"/>, in plain words; empty when that is not known.</summary>
        public string Cause { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the name of the work, e.g. <c>read</c>, when many of the same on one device may be shown as one
        /// line; empty for a transfer that always stands alone.
        /// </summary>
        public string Work { get; set; } = string.Empty;

        /// <summary>Gets or sets the first block it is about; -1 when it is not about blocks.</summary>
        public long Block { get; set; } = -1;

        /// <summary>Gets or sets how many blocks; -1 when it is not about blocks.</summary>
        public long Blocks { get; set; } = -1;

        /// <summary>Gets what happened in it, in order.</summary>
        public List<BusTransferStep> Steps => _steps;

        /// <summary>Gets the data bytes that went to the device, or null when they are no longer kept.</summary>
        public List<byte>? DataToDevice { get; private set; } = new List<byte>();

        /// <summary>Gets the data bytes that came from the device, or null when they are no longer kept.</summary>
        public List<byte>? DataFromDevice { get; private set; } = new List<byte>();

        /// <summary>Lets go of the data bytes, to save memory; the counts stay.</summary>
        public void ForgetData()
        {
            DataToDevice = null;
            DataFromDevice = null;
        }
    }
}
