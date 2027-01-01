//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// The bytes of one transfer as lines of text for a window: the data, and the commands that went
    /// with it. The data lines are the ones <c>bus.transfer</c> prints.
    /// </summary>
    public static class BusTransferBytes
    {
        /// <summary>How many bytes of one step are shown in the list of the steps at most.</summary>
        public const int MostOfStep = 4096;

        /// <summary>Reads the bytes of one step of a transfer.</summary>
        /// <param name="source">The bus, for its characters.</param>
        /// <param name="transfer">The transfer.</param>
        /// <param name="index">Which of its steps.</param>
        /// <param name="into">The lines; emptied first. None when the bytes are not kept.</param>
        public static void ReadStep(IBusTransferSource source, BusTransfer transfer, int index, List<string> into)
        {
            into.Clear();
            if (index < 0 || index >= transfer.Steps.Count)
            {
                return;
            }
            BusTransferStep step = transfer.Steps[index];
            IReadOnlyList<byte>? bytes = step.Raw;
            int from = 0;
            int count = bytes == null ? 0 : bytes.Count;
            if (bytes == null && step.Bytes > 0)
            {
                // The data of all steps one way lies in one list, in order. Only when the steps make up
                // the whole of it is it known which bytes are this step's.
                bool toDevice = step.Member < 0;
                bytes = toDevice ? transfer.DataToDevice : transfer.DataFromDevice;
                long before = 0;
                long all = 0;
                for (int i = 0; i < transfer.Steps.Count; i++)
                {
                    BusTransferStep other = transfer.Steps[i];
                    if (other.Raw != null || (other.Member < 0) != toDevice)
                    {
                        continue;
                    }
                    before += i < index ? other.Bytes : 0;
                    all += other.Bytes;
                }
                if (bytes == null || bytes.Count != all)
                {
                    return;
                }
                from = (int)before;
                count = (int)step.Bytes;
            }
            if (bytes == null || count == 0)
            {
                return;
            }

            // Counted from the first byte of the step, so cut out first.
            byte[] part = new byte[System.Math.Min(count, MostOfStep)];
            for (int i = 0; i < part.Length; i++)
            {
                part[i] = bytes[from + i];
            }
            StringBuilder line = new StringBuilder();
            for (int at = 0; at < part.Length; at += 16)
            {
                line.Clear();
                BusTraceWriter.AppendHexLine(line, part, at, 16, source);
                into.Add(line.ToString().TrimStart());
            }
            if (count > part.Length)
            {
                into.Add("and " + (count - part.Length).ToString("N0", CultureInfo.InvariantCulture) + " bytes more; all of them are under Bytes");
            }
        }

        /// <summary>Reads the data, both ways. Call from the machine thread or under the engine's lock.</summary>
        /// <param name="source">The bus.</param>
        /// <param name="transfer">The transfer.</param>
        /// <param name="into">Emptied, then given the lines.</param>
        public static void ReadData(IBusTransferSource source, BusTransfer transfer, List<string> into)
        {
            into.Clear();
            StringWriter text = new StringWriter();
            BusTraceWriter.WriteBytes(text, source, transfer);
            StringReader lines = new StringReader(text.ToString());
            for (string? line = lines.ReadLine(); line != null; line = lines.ReadLine())
            {
                into.Add(line.StartsWith("    ", System.StringComparison.Ordinal) ? line.Substring(4) : line);
            }
        }

        /// <summary>
        /// Reads the bytes with a name (commands) that went over the bus during a transfer. Call from
        /// the machine thread or under the engine's lock.
        /// </summary>
        /// <param name="trace">The trace.</param>
        /// <param name="lines">The same bus, for reading its byte records.</param>
        /// <param name="transfer">The transfer.</param>
        /// <param name="clockHz">The CPU's clock; 0 when it is not known.</param>
        /// <param name="into">Emptied, then given the lines.</param>
        public static void ReadCommands(IBusTraceSource trace, IBusLineSource lines, BusTransfer transfer, double clockHz, List<string> into)
        {
            into.Clear();
            BusTraceRecorder store = trace.Recorder;
            for (int i = store.FirstAtOrAfter(transfer.FirstRecord); i < store.Count; i++)
            {
                BusTraceRecord record = store.Get(i);
                if (record.Number > transfer.LastRecord)
                {
                    return;
                }
                if (lines.TryReadByte(in record, out BusByteMark mark) && mark.Name.Length > 0)
                {
                    into.Add("+" + BusTraceWriter.Length(record.Time - transfer.Start, clockHz).PadRight(10)
                        + mark.Value.ToString("X2", CultureInfo.InvariantCulture) + "  " + mark.Name);
                }
            }
        }
    }
}
