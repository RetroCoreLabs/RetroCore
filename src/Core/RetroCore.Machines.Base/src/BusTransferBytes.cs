//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// The bytes of one transfer as lines of text for a window: the data, and the commands that went
    /// with it. The data lines are the ones <c>bus.transfer</c> prints.
    /// </summary>
    public static class BusTransferBytes
    {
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
