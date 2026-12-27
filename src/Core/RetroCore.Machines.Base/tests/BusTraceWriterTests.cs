//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using NUnit.Framework;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>What a bus trace looks like in a file: text, CSV and JSON.</summary>
    [TestFixture]
    public class BusTraceWriterTests
    {
        private const double ClockHz = 1000000;

        /// <summary>Text is the line bus.dump prints; a marker names its buses.</summary>
        [Test]
        public void Text_IsOneLineForEachRecord()
        {
            string[] lines = Lines(Records(BusTraceFormat.Text));

            Assert.That(lines, Is.EqualTo(new[] { "#7  t=1500000  iec  data: \"A\", last", "#8  t=1600000  mark: here (on iec, memory)" }));
        }

        /// <summary>A field with a comma or a quotation mark is quoted, as a spreadsheet reads it.</summary>
        [Test]
        public void Csv_QuotesWhatNeedsIt()
        {
            string[] lines = Lines(Records(BusTraceFormat.Csv));

            Assert.That(lines, Is.EqualTo(new[]
            {
                "record,cycles,seconds,bus,marker,text",
                "7,1500000,1.500000,iec,no,\"data: \"\"A\"\", last\"",
                "8,1600000,1.600000,\"iec, memory\",yes,here",
            }));
        }

        /// <summary>The JSON parses and carries the numbers as numbers.</summary>
        [Test]
        public void Json_CarriesTheSame()
        {
            using JsonDocument document = JsonDocument.Parse(Records(BusTraceFormat.Json));
            JsonElement records = document.RootElement.GetProperty("records");

            Assert.That(records.GetArrayLength(), Is.EqualTo(2));
            Assert.That(records[0].GetProperty("record").GetInt64(), Is.EqualTo(7));
            Assert.That(records[0].GetProperty("seconds").GetDouble(), Is.EqualTo(1.5));
            Assert.That(records[0].GetProperty("text").GetString(), Is.EqualTo("data: \"A\", last"));
            Assert.That(records[1].GetProperty("marker").GetBoolean(), Is.True);
        }

        /// <summary>A transfer in text: its line, its steps and its bytes.</summary>
        [Test]
        public void Transfer_InText_HasItsStepsAndBytes()
        {
            string[] lines = Lines(Transfers(BusTraceFormat.Text));

            Assert.That(lines, Is.EqualTo(new[]
            {
                "3  2.000000 s  LOAD \"A\": ERROR, it broke, 18 bytes, 1.50 s, fast (records #10 to #40)",
                "    +0 us  computer asks",
                "    +500 us  drive sends (1.50 s)",
                "    18 bytes from the device:",
                "    0000  41 41 41 41 41 41 41 41 41 41 41 41 41 41 41 41  AAAAAAAAAAAAAAAA",
                "    0010  41 41                                            AA",
            }));
        }

        /// <summary>A transfer in JSON has the numbers, the steps and the bytes in hex.</summary>
        [Test]
        public void Transfer_InJson_HasItsStepsAndBytes()
        {
            using JsonDocument document = JsonDocument.Parse(Transfers(BusTraceFormat.Json));
            JsonElement transfer = document.RootElement.GetProperty("transfers")[0];

            Assert.That(transfer.GetProperty("failed").GetBoolean(), Is.True);
            Assert.That(transfer.GetProperty("bytesFromDevice").GetInt64(), Is.EqualTo(18));
            Assert.That(transfer.GetProperty("steps")[1].GetProperty("who").GetString(), Is.EqualTo("drive"));
            Assert.That(transfer.GetProperty("dataFromDevice").GetString(), Does.StartWith("4141"));
        }

        private static string Records(BusTraceFormat format)
        {
            List<BusTraceTimelineEntry> entries = new List<BusTraceTimelineEntry>
            {
                new BusTraceTimelineEntry(7, 1500000, "iec", "data: \"A\", last", string.Empty),
                new BusTraceTimelineEntry(8, 1600000, "iec", "here", "iec, memory"),
            };
            StringWriter output = new StringWriter();
            BusTraceWriter.Write(output, entries, format, ClockHz, true);
            return output.ToString();
        }

        private static string Transfers(BusTraceFormat format)
        {
            BusTransfer transfer = new BusTransfer(3, 10, 2000000)
            {
                What = "LOAD \"A\"",
                Member = 8,
                BytesFromDevice = 18,
                How = "fast",
                Result = "it broke",
                IsFailed = true,
                IsFinished = true,
                LastRecord = 40,
                End = 3500000,
            };
            for (int i = 0; i < 18; i++)
            {
                transfer.DataFromDevice!.Add(0x41);
            }
            transfer.Steps.Add(new BusTransferStep(10, 2000000, -1, "asks"));
            transfer.Steps.Add(new BusTransferStep(11, 2000500, 8, "sends") { End = 3500000 });
            StringWriter output = new StringWriter();
            BusTraceWriter.WriteTransfers(output, new Names(), new[] { transfer }, format, ClockHz, true, true);
            return output.ToString();
        }

        private static string[] Lines(string text)
        {
            return text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
        }

        private sealed class Names : IBusTransferSource
        {
            public IReadOnlyList<BusTransfer> Transfers => new BusTransfer[0];

            public string MemberName(int member) => member < 0 ? "computer" : "drive";
        }
    }
}
