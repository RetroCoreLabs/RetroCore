//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// A transfer as a list shows it: a copy in words, so a window can show it without the machine's
    /// lock while the transfer itself goes on.
    /// </summary>
    public sealed class BusTransferRow
    {
        private readonly BusTransferStepRow[] _steps;
        private readonly string _resultAlone;

        /// <summary>Copies a transfer. Call from the machine thread or under the engine's lock.</summary>
        /// <param name="source">The bus, for the names of its devices.</param>
        /// <param name="transfer">The transfer.</param>
        /// <param name="clockHz">The CPU's clock; 0 when it is not known.</param>
        public BusTransferRow(IBusTransferSource source, BusTransfer transfer, double clockHz)
        {
            Id = transfer.Id;
            Member = transfer.Member;
            Channel = transfer.Channel;
            What = transfer.What;
            How = transfer.How;
            Bytes = transfer.BytesToDevice + transfer.BytesFromDevice;
            Start = transfer.Start;
            End = transfer.End;
            Time = clockHz > 0
                ? (transfer.Start / clockHz).ToString("0.000", CultureInfo.InvariantCulture)
                : transfer.Start.ToString(CultureInfo.InvariantCulture);
            Took = BusTraceWriter.Length(transfer.End - transfer.Start, clockHz);
            IsFinished = transfer.IsFinished;
            IsFailed = transfer.IsFailed;
            Result = transfer.IsFailed ? transfer.Result : BusTraceWriter.ResultOf(transfer);
            _resultAlone = transfer.Result;
            IsNote = transfer.IsNote;
            Cause = transfer.Cause;
            Work = transfer.Work;
            Block = transfer.Block;
            Blocks = transfer.Blocks;
            BytesToDevice = transfer.BytesToDevice;
            FirstRecord = transfer.FirstRecord;
            LastRecord = transfer.LastRecord;
            _steps = new BusTransferStepRow[transfer.Steps.Count];
            for (int i = 0; i < _steps.Length; i++)
            {
                BusTransferStep step = transfer.Steps[i];
                _steps[i] = new BusTransferStepRow(
                    step.Member, source.MemberName(step.Member), step.Text, BytesInWords(step.Bytes),
                    step.End == step.Start ? string.Empty : BusTraceWriter.Length(step.End - step.Start, clockHz), step.Start)
                {
                    Record = step.Record,
                    LastRecord = step.LastRecord,
                    End = step.End,
                    HasBytes = step.Bytes > 0 || step.Raw != null,
                };
            }
        }

        /// <summary>Gets the number in the bus's list.</summary>
        public int Id { get; }

        /// <summary>Gets the device; -1 when there is none.</summary>
        public int Member { get; }

        /// <summary>Gets the channel; -1 when there is none.</summary>
        public int Channel { get; }

        /// <summary>Gets when it started, in seconds, or in cycles when the clock is not known.</summary>
        public string Time { get; }

        /// <summary>Gets what it is.</summary>
        public string What { get; }

        /// <summary>Gets how many bytes of data it moved.</summary>
        public long Bytes { get; }

        /// <summary>Gets how long it took.</summary>
        public string Took { get; }

        /// <summary>Gets the way it went.</summary>
        public string How { get; }

        /// <summary>Gets how it ended, in words.</summary>
        public string Result { get; }

        /// <summary>Gets whether it is over.</summary>
        public bool IsFinished { get; }

        /// <summary>Gets whether it went wrong.</summary>
        public bool IsFailed { get; }

        /// <summary>Gets when it started, in the trace's clock.</summary>
        public ulong Start { get; }

        /// <summary>Gets when it ended, or the last that was seen of it.</summary>
        public ulong End { get; }

        /// <summary>Gets whether it ended in a way worth a note, but is no fault, e.g. an empty drive.</summary>
        public bool IsNote { get; }

        /// <summary>Gets why it failed or is worth a note, in a sentence; empty when there is nothing to say.</summary>
        public string Cause { get; }

        /// <summary>Gets the kind of work, e.g. <c>read</c>; transfers of the same work may be told as one. Empty when it stands alone.</summary>
        public string Work { get; }

        /// <summary>Gets the first block it is about; -1 for none.</summary>
        public long Block { get; }

        /// <summary>Gets how many blocks; -1 when it is not about blocks.</summary>
        public long Blocks { get; }

        /// <summary>Gets how many of its bytes went to the device.</summary>
        public long BytesToDevice { get; }

        /// <summary>Gets the number of its first record.</summary>
        public long FirstRecord { get; }

        /// <summary>Gets the number of its last record.</summary>
        public long LastRecord { get; }

        /// <summary>Gets what happened in it, in order.</summary>
        public IReadOnlyList<BusTransferStepRow> Steps => _steps;

        /// <summary>Says whether this copy still tells what the transfer is now.</summary>
        /// <param name="transfer">The transfer.</param>
        /// <returns>False when it has changed.</returns>
        public bool IsCurrent(BusTransfer transfer)
        {
            return Id == transfer.Id && End == transfer.End && Start == transfer.Start && IsFinished == transfer.IsFinished
                && IsFailed == transfer.IsFailed && Bytes == transfer.BytesToDevice + transfer.BytesFromDevice
                && IsNote == transfer.IsNote && LastRecord == transfer.LastRecord && Cause == transfer.Cause
                && What == transfer.What && _resultAlone == transfer.Result && _steps.Length == transfer.Steps.Count;
        }

        /// <summary>
        /// Brings a list of copies up to date with a bus. A transfer that did not change keeps its
        /// copy, so a list of thousands costs little. Call from the machine thread or under the
        /// engine's lock.
        /// </summary>
        /// <param name="source">The bus.</param>
        /// <param name="clockHz">The CPU's clock; 0 when it is not known.</param>
        /// <param name="rows">The copies, one for each transfer.</param>
        public static void Update(IBusTransferSource source, double clockHz, List<BusTransferRow> rows)
        {
            IReadOnlyList<BusTransfer> transfers = source.Transfers;
            // The bus drops its oldest transfer for each new one when its list is full.
            int gone = 0;
            while (gone < rows.Count && (transfers.Count == 0 || rows[gone].Id < transfers[0].Id))
            {
                gone++;
            }
            rows.RemoveRange(0, gone);
            for (int i = 0; i < transfers.Count; i++)
            {
                if (i == rows.Count)
                {
                    rows.Add(new BusTransferRow(source, transfers[i], clockHz));
                }
                else if (!rows[i].IsCurrent(transfers[i]))
                {
                    rows[i] = new BusTransferRow(source, transfers[i], clockHz);
                }
            }
            if (rows.Count > transfers.Count)
            {
                rows.RemoveRange(transfers.Count, rows.Count - transfers.Count);
            }
        }

        private static string BytesInWords(long bytes)
        {
            return bytes == 0 ? string.Empty : bytes.ToString("N0", CultureInfo.InvariantCulture) + (bytes == 1 ? " byte" : " bytes");
        }
    }
}
