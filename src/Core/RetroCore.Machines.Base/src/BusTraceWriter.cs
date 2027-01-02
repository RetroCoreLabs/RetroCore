//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Writes what bus traces kept, records and transfers, as text, CSV or JSON. One place for the
    /// <c>bus.*</c> commands, the MCP tools and the windows, so the same thing reads the same
    /// everywhere.
    /// </summary>
    /// <remarks>
    /// Times are stored in cycles of the clock the machine declares, counted by its scheduler and not by
    /// the CPU, which may run faster for a while (the C128 in FAST mode). Where that clock is known they
    /// are also given in seconds.
    /// </remarks>
    public static class BusTraceWriter
    {
        // Writes what stands inside the braces of a JSON object.
        private delegate void JsonBody(Utf8JsonWriter json);

        // Text is for people and files, not for a web page: keep signs like " and arrows readable.
        private static readonly JsonWriterOptions s_json = new JsonWriterOptions
        {
            Indented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        /// <summary>Reads the name of a format.</summary>
        /// <param name="name">text, csv or json; empty is text.</param>
        /// <param name="format">The format.</param>
        /// <returns>False when there is no such format.</returns>
        public static bool TryParseFormat(string? name, out BusTraceFormat format)
        {
            format = BusTraceFormat.Text;
            string word = name == null ? string.Empty : name.Trim();
            if (word.Length == 0 || string.Equals(word, "text", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (string.Equals(word, "csv", StringComparison.OrdinalIgnoreCase))
            {
                format = BusTraceFormat.Csv;
                return true;
            }
            if (string.Equals(word, "json", StringComparison.OrdinalIgnoreCase))
            {
                format = BusTraceFormat.Json;
                return true;
            }
            return false;
        }

        /// <summary>One record as a line of words, without a line end.</summary>
        /// <param name="line">Where to write.</param>
        /// <param name="entry">The record.</param>
        /// <param name="nameBus">True to name its bus, in a list of several.</param>
        public static void AppendLine(StringBuilder line, in BusTraceTimelineEntry entry, bool nameBus)
        {
            line.Append('#').Append(entry.Number.ToString(CultureInfo.InvariantCulture))
                .Append("  t=").Append(entry.Time.ToString(CultureInfo.InvariantCulture))
                .Append("  ");
            if (entry.IsMarker)
            {
                line.Append("mark: ").Append(entry.Text);
                if (nameBus)
                {
                    line.Append(" (on ").Append(entry.MarkerBuses).Append(')');
                }
                return;
            }
            if (nameBus)
            {
                line.Append(entry.BusId).Append("  ");
            }
            line.Append(entry.Text);
        }

        /// <summary>Writes records.</summary>
        /// <param name="output">Where to write.</param>
        /// <param name="entries">The records, in order.</param>
        /// <param name="format">The form.</param>
        /// <param name="clockHz">The CPU's clock; 0 when it is not known.</param>
        /// <param name="nameBus">True to name each record's bus in the text form (the others always do).</param>
        public static void Write(TextWriter output, IReadOnlyList<BusTraceTimelineEntry> entries, BusTraceFormat format, double clockHz, bool nameBus)
        {
            Write(output, entries, format, clockHz, nameBus, -1);
        }

        /// <summary>Writes records, and in JSON the record number to read on from.</summary>
        /// <param name="output">Where to write.</param>
        /// <param name="entries">The records, in order.</param>
        /// <param name="format">The form.</param>
        /// <param name="clockHz">The CPU's clock; 0 when it is not known.</param>
        /// <param name="nameBus">True to name each record's bus in the text form (the others always do).</param>
        /// <param name="after">
        /// The number of the last record the reader has now, written as <c>after</c> in JSON so a reader that got
        /// no record still knows where to read on; negative to leave it out.
        /// </param>
        public static void Write(TextWriter output, IReadOnlyList<BusTraceTimelineEntry> entries, BusTraceFormat format, double clockHz, bool nameBus, long after)
        {
            if (format == BusTraceFormat.Json)
            {
                WriteJson(output, entries, clockHz, after);
                return;
            }
            StringBuilder line = new StringBuilder(128);
            if (format == BusTraceFormat.Csv)
            {
                output.WriteLine("record,cycles,seconds,bus,marker,text");
            }
            for (int i = 0; i < entries.Count; i++)
            {
                BusTraceTimelineEntry entry = entries[i];
                line.Clear();
                if (format == BusTraceFormat.Text)
                {
                    AppendLine(line, in entry, nameBus);
                }
                else
                {
                    line.Append(entry.Number.ToString(CultureInfo.InvariantCulture)).Append(',')
                        .Append(entry.Time.ToString(CultureInfo.InvariantCulture)).Append(',')
                        .Append(Seconds(entry.Time, clockHz)).Append(',');
                    AppendCsv(line, entry.IsMarker ? entry.MarkerBuses : entry.BusId);
                    line.Append(entry.IsMarker ? ",yes," : ",no,");
                    AppendCsv(line, entry.Text);
                }
                output.WriteLine(line.ToString());
            }
        }

        /// <summary>Writes transfers.</summary>
        /// <param name="output">Where to write.</param>
        /// <param name="source">The bus, for the names of its devices.</param>
        /// <param name="transfers">The transfers, in order.</param>
        /// <param name="format">The form.</param>
        /// <param name="clockHz">The CPU's clock; 0 when it is not known.</param>
        /// <param name="steps">True to write the steps too (text and JSON).</param>
        /// <param name="bytes">True to write the data bytes too (text and JSON).</param>
        public static void WriteTransfers(TextWriter output, IBusTransferSource source, IReadOnlyList<BusTransfer> transfers, BusTraceFormat format, double clockHz, bool steps, bool bytes)
        {
            if (format == BusTraceFormat.Json)
            {
                WriteTransfersJson(output, source, transfers, clockHz, steps, bytes);
                return;
            }
            StringBuilder line = new StringBuilder(128);
            if (format == BusTraceFormat.Csv)
            {
                output.WriteLine("number,cycles,seconds,took cycles,took seconds,what,device,channel,bytes to device,bytes from device,how,result,failed,first record,last record");
            }
            for (int i = 0; i < transfers.Count; i++)
            {
                BusTransfer transfer = transfers[i];
                line.Clear();
                if (format == BusTraceFormat.Csv)
                {
                    AppendTransferCsv(line, source, transfer, clockHz);
                    output.WriteLine(line.ToString());
                    continue;
                }
                AppendTransferLine(line, transfer, clockHz);
                output.WriteLine(line.ToString());
                if (steps)
                {
                    WriteSteps(output, source, transfer, clockHz);
                }
                if (bytes)
                {
                    WriteBytes(output, source, transfer);
                }
            }
        }

        /// <summary>Writes the lines of a bus as they are now.</summary>
        /// <param name="output">Where to write.</param>
        /// <param name="source">The bus, for the names of its devices.</param>
        /// <param name="lines">The lines.</param>
        /// <param name="json">True for JSON, false for text.</param>
        public static void WriteLines(TextWriter output, IBusTransferSource? source, IReadOnlyList<BusLineState> lines, bool json)
        {
            if (json)
            {
                WriteObject(output, writer =>
                {
                    writer.WriteStartArray("lines");
                    for (int i = 0; i < lines.Count; i++)
                    {
                        writer.WriteStartObject();
                        writer.WriteString("line", lines[i].Name);
                        writer.WriteBoolean("low", lines[i].IsLow);
                        writer.WriteStartArray("heldBy");
                        for (int h = 0; h < lines[i].Holders.Length; h++)
                        {
                            writer.WriteNumberValue(lines[i].Holders[h]);
                        }
                        writer.WriteEndArray();
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                });
                return;
            }
            for (int i = 0; i < lines.Count; i++)
            {
                output.WriteLine(lines[i].Name.PadRight(6) + (lines[i].IsLow ? "low, held by " + HoldersOf(source, lines[i]) : "high"));
            }
        }

        /// <summary>Who holds a line, by name, with commas.</summary>
        /// <param name="source">The bus, for the names of its devices; null for their numbers.</param>
        /// <param name="line">The line.</param>
        /// <returns>The names; "nobody" when no device says it holds the line.</returns>
        public static string HoldersOf(IBusTransferSource? source, in BusLineState line)
        {
            if (line.Holders.Length == 0)
            {
                return "nobody";
            }
            StringBuilder names = new StringBuilder();
            for (int i = 0; i < line.Holders.Length; i++)
            {
                int member = line.Holders[i];
                names.Append(i > 0 ? ", " : string.Empty)
                    .Append(source != null ? source.MemberName(member) : member.ToString(CultureInfo.InvariantCulture));
            }
            return names.ToString();
        }

        /// <summary>Writes what a wait for an event gave, as JSON.</summary>
        /// <param name="output">Where to write.</param>
        /// <param name="wait">The wait, over.</param>
        /// <param name="text">The event that was waited for.</param>
        /// <param name="clockHz">The CPU's clock; 0 when it is not known.</param>
        public static void WriteWait(TextWriter output, BusEventWait wait, string text, double clockHz)
        {
            WriteObject(output, json =>
            {
                json.WriteBoolean("found", wait.IsFound);
                json.WriteString("event", text);
                if (wait.IsFound)
                {
                    json.WriteNumber("record", wait.Record);
                    WriteTime(json, wait.Time, clockHz);
                    json.WriteString("text", wait.Words);
                }
            });
        }

        /// <summary>Writes the bus events that stop a machine, as JSON.</summary>
        /// <param name="output">Where to write.</param>
        /// <param name="stops">The events.</param>
        /// <param name="reason">Why the machine stands still, or empty.</param>
        public static void WriteStops(TextWriter output, IReadOnlyList<BusEventStop> stops, string reason)
        {
            WriteObject(output, json =>
            {
                json.WriteString("standsAt", reason);
                json.WriteStartArray("stops");
                for (int i = 0; i < stops.Count; i++)
                {
                    json.WriteStartObject();
                    json.WriteNumber("number", stops[i].Number);
                    json.WriteString("bus", stops[i].BusId);
                    json.WriteString("event", stops[i].Text);
                    json.WriteNumber("came", stops[i].Hits);
                    json.WriteString("cannotComeNow", stops[i].WhyNot());
                    json.WriteEndObject();
                }
                json.WriteEndArray();
            });
        }

        /// <summary>
        /// Some bytes as one line of a listing: the place of the first, the bytes in hex, and
        /// their characters.
        /// </summary>
        /// <param name="line">Where to write.</param>
        /// <param name="data">All the bytes.</param>
        /// <param name="from">The first byte of this line.</param>
        /// <param name="perLine">How many bytes a line has.</param>
        /// <param name="source">The bus, for the characters of its bytes.</param>
        public static void AppendHexLine(StringBuilder line, IReadOnlyList<byte> data, int from, int perLine, IBusTransferSource source)
        {
            line.Append(from.ToString("X4", CultureInfo.InvariantCulture)).Append("  ");
            for (int i = from; i < from + perLine; i++)
            {
                line.Append(i < data.Count ? data[i].ToString("X2", CultureInfo.InvariantCulture) : "  ").Append(' ');
            }
            line.Append(' ');
            for (int i = from; i < from + perLine && i < data.Count; i++)
            {
                line.Append(source.Character(data[i]));
            }
        }

        /// <summary>A length of time in the unit it reads best in: "12.4 s", "3.2 ms", "85 us".</summary>
        /// <param name="cycles">The CPU cycles.</param>
        /// <param name="clockHz">The CPU's clock; 0 gives the cycles.</param>
        /// <returns>The text.</returns>
        public static string Length(ulong cycles, double clockHz)
        {
            if (clockHz <= 0)
            {
                return cycles.ToString("N0", CultureInfo.InvariantCulture) + " cycles";
            }
            double seconds = cycles / clockHz;
            if (seconds >= 1)
            {
                return seconds.ToString("0.00", CultureInfo.InvariantCulture) + " s";
            }
            return seconds >= 0.001
                ? (seconds * 1000).ToString("0.0", CultureInfo.InvariantCulture) + " ms"
                : (seconds * 1000000).ToString("0", CultureInfo.InvariantCulture) + " us";
        }

        /// <summary>A moment in seconds with six decimals, or empty without a clock.</summary>
        /// <param name="cycles">The CPU cycles.</param>
        /// <param name="clockHz">The CPU's clock; 0 when it is not known.</param>
        /// <returns>The text.</returns>
        public static string Seconds(ulong cycles, double clockHz)
        {
            return clockHz > 0 ? (cycles / clockHz).ToString("0.000000", CultureInfo.InvariantCulture) : string.Empty;
        }

        // ── Text ──

        private static void AppendTransferLine(StringBuilder line, BusTransfer transfer, double clockHz)
        {
            line.Append(transfer.Id.ToString(CultureInfo.InvariantCulture)).Append("  ");
            line.Append(clockHz > 0 ? Seconds(transfer.Start, clockHz) + " s" : "t=" + transfer.Start.ToString(CultureInfo.InvariantCulture));
            line.Append("  ").Append(transfer.What).Append(": ").Append(ResultOf(transfer));
            long bytes = transfer.BytesToDevice + transfer.BytesFromDevice;
            if (bytes > 0)
            {
                line.Append(", ").Append(bytes.ToString("N0", CultureInfo.InvariantCulture)).Append(bytes == 1 ? " byte" : " bytes");
            }
            line.Append(", ").Append(Length(transfer.End - transfer.Start, clockHz));
            if (transfer.How.Length > 0)
            {
                line.Append(", ").Append(transfer.How);
            }
            line.Append(" (records #").Append(transfer.FirstRecord.ToString(CultureInfo.InvariantCulture))
                .Append(" to #").Append(transfer.LastRecord.ToString(CultureInfo.InvariantCulture)).Append(')');
        }

        /// <summary>How a transfer ended, or that it goes on.</summary>
        /// <param name="transfer">The transfer.</param>
        /// <returns>The words.</returns>
        public static string ResultOf(BusTransfer transfer)
        {
            if (!transfer.IsFinished)
            {
                return transfer.BytesFromDevice + transfer.BytesToDevice == 0 && transfer.How.Length == 0 ? "going on, no byte yet" : "going on";
            }
            return (transfer.IsFailed ? "ERROR, " : string.Empty) + (transfer.Result.Length > 0 ? transfer.Result : "done");
        }

        private static void WriteSteps(TextWriter output, IBusTransferSource source, BusTransfer transfer, double clockHz)
        {
            for (int i = 0; i < transfer.Steps.Count; i++)
            {
                BusTransferStep step = transfer.Steps[i];
                output.WriteLine("    +" + Length(step.Start - transfer.Start, clockHz) + "  " + source.MemberName(step.Member) + " " + step.Text
                    + (step.End > step.Start ? " (" + Length(step.End - step.Start, clockHz) + ")" : string.Empty));
            }
        }

        /// <summary>Writes the data of a transfer, first what went to the device, then what came from it.</summary>
        /// <param name="output">Where to.</param>
        /// <param name="source">The bus, for its characters.</param>
        /// <param name="transfer">The transfer.</param>
        public static void WriteBytes(TextWriter output, IBusTransferSource source, BusTransfer transfer)
        {
            WriteBytes(output, source, "to the device", transfer.DataToDevice, transfer.BytesToDevice);
            WriteBytes(output, source, "from the device", transfer.DataFromDevice, transfer.BytesFromDevice);
        }

        private static void WriteBytes(TextWriter output, IBusTransferSource source, string way, List<byte>? data, long count)
        {
            if (count == 0)
            {
                return;
            }
            if (data == null || data.Count == 0)
            {
                output.WriteLine("    " + count.ToString("N0", CultureInfo.InvariantCulture) + " bytes " + way + ", not kept");
                return;
            }
            output.WriteLine("    " + data.Count.ToString("N0", CultureInfo.InvariantCulture) + " bytes " + way + ":");
            StringBuilder line = new StringBuilder(96);
            for (int at = 0; at < data.Count; at += 16)
            {
                line.Clear();
                line.Append("    ");
                AppendHexLine(line, data, at, 16, source);
                output.WriteLine(line.ToString());
            }
        }

        // ── CSV ──

        private static void AppendTransferCsv(StringBuilder line, IBusTransferSource source, BusTransfer transfer, double clockHz)
        {
            ulong took = transfer.End - transfer.Start;
            line.Append(transfer.Id.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(transfer.Start.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(Seconds(transfer.Start, clockHz)).Append(',')
                .Append(took.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(Seconds(took, clockHz)).Append(',');
            AppendCsv(line, transfer.What);
            line.Append(',');
            AppendCsv(line, transfer.Member >= 0 ? source.MemberName(transfer.Member) : string.Empty);
            line.Append(',').Append(transfer.Channel >= 0 ? transfer.Channel.ToString(CultureInfo.InvariantCulture) : string.Empty)
                .Append(',').Append(transfer.BytesToDevice.ToString(CultureInfo.InvariantCulture))
                .Append(',').Append(transfer.BytesFromDevice.ToString(CultureInfo.InvariantCulture)).Append(',');
            AppendCsv(line, transfer.How);
            line.Append(',');
            AppendCsv(line, transfer.IsFinished ? transfer.Result : "going on");
            line.Append(transfer.IsFailed ? ",yes," : ",no,")
                .Append(transfer.FirstRecord.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(transfer.LastRecord.ToString(CultureInfo.InvariantCulture));
        }

        // A field with a comma, a quotation mark or a line end goes in quotation marks (RFC 4180).
        private static void AppendCsv(StringBuilder line, string field)
        {
            if (field.AsSpan().IndexOfAny(",\"\r\n") < 0)
            {
                line.Append(field);
                return;
            }
            line.Append('"').Append(field.Replace("\"", "\"\"", StringComparison.Ordinal)).Append('"');
        }

        // ── JSON ──

        // One JSON object, written to memory first because the writer makes UTF-8 bytes.
        private static void WriteObject(TextWriter output, JsonBody body)
        {
            using MemoryStream buffer = new MemoryStream();
            using (Utf8JsonWriter json = new Utf8JsonWriter(buffer, s_json))
            {
                json.WriteStartObject();
                body(json);
                json.WriteEndObject();
            }
            output.WriteLine(Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length));
        }

        private static void WriteJson(TextWriter output, IReadOnlyList<BusTraceTimelineEntry> entries, double clockHz, long after)
        {
            WriteObject(output, json =>
            {
                json.WriteNumber("clockHz", clockHz);
                if (after >= 0)
                {
                    json.WriteNumber("after", after);
                }
                json.WriteStartArray("records");
                for (int i = 0; i < entries.Count; i++)
                {
                    BusTraceTimelineEntry entry = entries[i];
                    json.WriteStartObject();
                    json.WriteNumber("record", entry.Number);
                    WriteTime(json, entry.Time, clockHz);
                    json.WriteString("bus", entry.IsMarker ? entry.MarkerBuses : entry.BusId);
                    if (entry.IsMarker)
                    {
                        json.WriteBoolean("marker", true);
                    }
                    json.WriteString("text", entry.Text);
                    json.WriteEndObject();
                }
                json.WriteEndArray();
            });
        }

        private static void WriteTransfersJson(TextWriter output, IBusTransferSource source, IReadOnlyList<BusTransfer> transfers, double clockHz, bool steps, bool bytes)
        {
            WriteObject(output, json =>
            {
                json.WriteNumber("clockHz", clockHz);
                json.WriteStartArray("transfers");
                for (int i = 0; i < transfers.Count; i++)
                {
                    WriteTransferJson(json, source, transfers[i], clockHz, steps, bytes);
                }
                json.WriteEndArray();
            });
        }

        private static void WriteTransferJson(Utf8JsonWriter json, IBusTransferSource source, BusTransfer transfer, double clockHz, bool steps, bool bytes)
        {
            json.WriteStartObject();
            json.WriteNumber("number", transfer.Id);
            WriteTime(json, transfer.Start, clockHz);
            json.WriteNumber("tookCycles", transfer.End - transfer.Start);
            json.WriteString("what", transfer.What);
            json.WriteNumber("device", transfer.Member);
            json.WriteNumber("channel", transfer.Channel);
            json.WriteNumber("bytesToDevice", transfer.BytesToDevice);
            json.WriteNumber("bytesFromDevice", transfer.BytesFromDevice);
            json.WriteString("how", transfer.How);
            json.WriteBoolean("finished", transfer.IsFinished);
            json.WriteBoolean("failed", transfer.IsFailed);
            json.WriteString("result", transfer.Result);
            json.WriteNumber("firstRecord", transfer.FirstRecord);
            json.WriteNumber("lastRecord", transfer.LastRecord);
            if (steps)
            {
                json.WriteStartArray("steps");
                for (int i = 0; i < transfer.Steps.Count; i++)
                {
                    BusTransferStep step = transfer.Steps[i];
                    json.WriteStartObject();
                    json.WriteNumber("record", step.Record);
                    WriteTime(json, step.Start, clockHz);
                    json.WriteNumber("tookCycles", step.End - step.Start);
                    json.WriteString("who", source.MemberName(step.Member));
                    json.WriteString("text", step.Text);
                    json.WriteEndObject();
                }
                json.WriteEndArray();
            }
            if (bytes)
            {
                WriteHex(json, "dataToDevice", transfer.DataToDevice);
                WriteHex(json, "dataFromDevice", transfer.DataFromDevice);
            }
            json.WriteEndObject();
        }

        private static void WriteTime(Utf8JsonWriter json, ulong time, double clockHz)
        {
            json.WriteNumber("cycles", time);
            if (clockHz > 0)
            {
                json.WriteNumber("seconds", Math.Round(time / clockHz, 6));
            }
        }

        // The bytes as one hex text; null when they are no longer kept.
        private static void WriteHex(Utf8JsonWriter json, string name, List<byte>? data)
        {
            if (data == null)
            {
                json.WriteNull(name);
                return;
            }
            json.WriteString(name, Convert.ToHexString(data.ToArray()));
        }
    }
}
