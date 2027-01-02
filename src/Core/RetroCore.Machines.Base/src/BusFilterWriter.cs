//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Writes what a bus monitor can be filtered on: the filter its trace records with now, every filter word the
    /// bus hands out with its values, and the filters saved for that kind of bus. As text for people, as JSON for
    /// programs.
    /// </summary>
    public static class BusFilterWriter
    {
        // Text is for people and files, not for a web page: keep signs like " readable.
        private static readonly JsonWriterOptions s_json = new JsonWriterOptions
        {
            Indented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        /// <summary>Writes one bus's filter, filter words and saved filters.</summary>
        /// <param name="output">Where to write.</param>
        /// <param name="entry">The bus, which records.</param>
        /// <param name="saved">The filters saved for its kind of bus.</param>
        /// <param name="json">True for one JSON object; false for lines of text.</param>
        public static void Write(TextWriter output, in DebugBusEntry entry, IReadOnlyList<BusSavedFilter> saved, bool json)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));
            if (saved == null) throw new ArgumentNullException(nameof(saved));
            IBusTraceSource trace = entry.Trace ?? throw new ArgumentException("The bus does not record.", nameof(entry));
            IBusFilterFields? fields = trace as IBusFilterFields;
            if (json)
            {
                WriteJson(output, in entry, trace, fields, saved);
                return;
            }
            output.WriteLine(trace.FilterText.Length == 0
                ? trace.Name + " records everything."
                : trace.Name + " records only: " + trace.FilterText);
            if (fields == null)
            {
                output.WriteLine("Filter words of this bus: " + trace.FilterHelp);
            }
            else
            {
                output.WriteLine("Filter words of this bus. Every term must fit; values in a term go with commas and any may fit; a minus sign in front takes those events away (-" + fields.FilterFields[0].Key + ":...).");
                string[] lines = BusRecordFilter.DescribeFields(fields).TrimEnd('\n').Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    output.WriteLine("  " + lines[i]);
                }
                output.WriteLine("  text:  words in the event as bus.dump prints it; in quotes when there is a space: text:\"READ ERROR\".");
            }
            if (saved.Count == 0)
            {
                output.WriteLine("No filter is saved for this kind of bus (bus.filter.save).");
                return;
            }
            output.WriteLine("Saved filters (bus.filter.load, or @name where a filter is asked for):");
            for (int i = 0; i < saved.Count; i++)
            {
                output.WriteLine("  " + saved[i].Name + "  " + saved[i].Text);
            }
        }

        /// <summary>Writes a list of saved filters.</summary>
        /// <param name="output">Where to write.</param>
        /// <param name="saved">The filters.</param>
        /// <param name="json">True for one JSON object; false for lines of text.</param>
        public static void WriteSaved(TextWriter output, IReadOnlyList<BusSavedFilter> saved, bool json)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));
            if (saved == null) throw new ArgumentNullException(nameof(saved));
            if (!json)
            {
                if (saved.Count == 0)
                {
                    output.WriteLine("No filter is saved.");
                }
                for (int i = 0; i < saved.Count; i++)
                {
                    output.WriteLine(saved[i].Kind + "  " + saved[i].Name + "  " + saved[i].Text);
                }
                return;
            }
            using MemoryStream buffer = new MemoryStream();
            using (Utf8JsonWriter writer = new Utf8JsonWriter(buffer, s_json))
            {
                writer.WriteStartObject();
                WriteSavedArray(writer, saved, true);
                writer.WriteEndObject();
            }
            output.WriteLine(Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length));
        }

        private static void WriteJson(TextWriter output, in DebugBusEntry entry, IBusTraceSource trace, IBusFilterFields? fields, IReadOnlyList<BusSavedFilter> saved)
        {
            using MemoryStream buffer = new MemoryStream();
            using (Utf8JsonWriter writer = new Utf8JsonWriter(buffer, s_json))
            {
                writer.WriteStartObject();
                writer.WriteString("bus", entry.Id);
                writer.WriteString("kind", BusFilterStore.KindName(entry.Kind));
                writer.WriteBoolean("tracing", trace.IsTracing);
                writer.WriteString("filter", trace.FilterText);
                writer.WriteStartArray("fields");
                IReadOnlyList<BusFilterField>? list = fields?.FilterFields;
                for (int i = 0; list != null && i < list.Count; i++)
                {
                    WriteField(writer, list[i]);
                }
                writer.WriteEndArray();
                WriteSavedArray(writer, saved, false);
                writer.WriteEndObject();
            }
            output.WriteLine(Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length));
        }

        private static void WriteField(Utf8JsonWriter writer, BusFilterField field)
        {
            writer.WriteStartObject();
            writer.WriteString("key", field.Key);
            writer.WriteStartArray("otherKeys");
            for (int k = 0; k < field.OtherKeys.Length; k++)
            {
                writer.WriteStringValue(field.OtherKeys[k]);
            }
            writer.WriteEndArray();
            writer.WriteString("description", field.Description);
            if (field.Form == BusFilterFieldForm.Names)
            {
                writer.WriteString("form", "names");
                writer.WriteStartArray("values");
                for (int v = 0; v < field.Values.Length; v++)
                {
                    BusFilterValue value = field.Values[v];
                    writer.WriteStartObject();
                    writer.WriteString("name", value.Name);
                    writer.WriteString("description", value.Description);
                    writer.WriteStartArray("otherNames");
                    for (int o = 0; o < value.OtherNames.Length; o++)
                    {
                        writer.WriteStringValue(value.OtherNames[o]);
                    }
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
            else
            {
                writer.WriteString("form", field.Form == BusFilterFieldForm.HexNumber ? "hex" : "decimal");
                writer.WriteString("lowest", field.WriteValue(field.Lowest));
                writer.WriteString("highest", field.WriteValue(field.Highest));
            }
            writer.WriteEndObject();
        }

        private static void WriteSavedArray(Utf8JsonWriter writer, IReadOnlyList<BusSavedFilter> saved, bool withKind)
        {
            writer.WriteStartArray("saved");
            for (int i = 0; i < saved.Count; i++)
            {
                writer.WriteStartObject();
                if (withKind)
                {
                    writer.WriteString("kind", saved[i].Kind);
                }
                writer.WriteString("name", saved[i].Name);
                writer.WriteString("filter", saved[i].Text);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }
    }
}
