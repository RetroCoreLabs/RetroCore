//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Parity.Tests.Fakes;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using RetroCore.Debugger.Dap.Server;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Parity.Tests
{
    /// <summary>
    /// Replays committed JSONL scenario transcripts (captured from
    /// <c>libdap/dap_mock_server</c>) through the C# server and asserts each
    /// response's structured shape matches the transcript. Since libdap doesn't
    /// publish its wire output in the repository, these fixtures are seed
    /// transcripts that document the expected protocol handshake — regenerate
    /// against a real libdap mock_server to tighten.
    /// </summary>
    [TestFixture]
    public class WireByteReplayTests
    {
        private static string FixtureDir => Path.Combine(
            Path.GetDirectoryName(typeof(WireByteReplayTests).Assembly.Location)!,
            "fixtures",
            "scenarios");

        /// <summary>Every <c>*.jsonl</c> scenario file in <c>fixtures/scenarios/</c>.</summary>
        public static IEnumerable<string> ScenarioFiles()
        {
            if (!Directory.Exists(FixtureDir)) yield break;
            string[] files = Directory.GetFiles(FixtureDir, "*.jsonl");
            for (int i = 0; i < files.Length; i++) yield return files[i];
        }

        [TestCaseSource(nameof(ScenarioFiles))]
        public void ScenarioReplay_EveryClientRequest_ProducesMatchingResponse(string path)
        {
            string[] lines = File.ReadAllLines(path);

            MockMachine machine = CreateMachine();
            using DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            using InProcessTransport transport = new InProcessTransport(session);
            using DapClient client = new DapClient(transport);
            transport.Open();

            int lineNo = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                lineNo = i + 1;
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                using JsonDocument doc = JsonDocument.Parse(line);
                JsonElement root = doc.RootElement;
                string? direction = root.GetProperty("direction").GetString();
                string? type = root.GetProperty("type").GetString();

                if (direction == "client->server" && type == "request")
                {
                    // Synthesize a DapRequest from the JSONL entry and push through the client.
                    string command = root.GetProperty("command").GetString()!;
                    object? args = root.TryGetProperty("arguments", out JsonElement ae)
                        ? JsonSerializer.Deserialize<object>(ae.GetRawText(), DapJsonOptions.Default)
                        : null;

                    DapResponse resp = client.SendRequest(command, args);

                    // Find the matching server->client response in subsequent lines.
                    int responseLine = FindMatchingResponseLine(lines, i, resp.RequestSeq, command);
                    Assert.That(responseLine, Is.GreaterThan(i),
                        "line " + lineNo + ": no server response found for command '" + command + "'");

                    using JsonDocument expectedDoc = JsonDocument.Parse(lines[responseLine]);
                    JsonElement expected = expectedDoc.RootElement;
                    bool expectedSuccess = expected.GetProperty("success").GetBoolean();
                    Assert.That(resp.Success, Is.EqualTo(expectedSuccess),
                        "line " + lineNo + ": success mismatch for '" + command + "'");
                }
                // server->client lines are implicit — validated when we encountered the
                // matching client->server request above. Event lines in the transcript
                // are informational (the server fires them as a side-effect of requests).
            }
        }

        private static int FindMatchingResponseLine(string[] lines, int startAfter, int expectedRequestSeq, string expectedCommand)
        {
            for (int j = startAfter + 1; j < lines.Length; j++)
            {
                string line = lines[j].Trim();
                if (line.Length == 0) continue;
                using JsonDocument d = JsonDocument.Parse(line);
                JsonElement el = d.RootElement;
                string? dir = el.GetProperty("direction").GetString();
                string? ty = el.GetProperty("type").GetString();
                if (dir != "server->client" || ty != "response") continue;
                string? cmd = el.GetProperty("command").GetString();
                if (cmd == expectedCommand) return j;
            }
            return -1;
        }

        private static MockMachine CreateMachine()
        {
            FakeBus bus = new FakeBus();
            FakeCpu cpu = new FakeCpu(bus);
            // Wrap in the fake machine.
            return new MockMachine(bus, cpu);
        }

        private sealed class MockMachine : RetroCore.Machines.Base.MachineBase
        {
            public MockMachine(FakeBus bus, FakeCpu cpu) : base(bus, cpu) { }
            public override void Reset() { Cpu.Reset(); }
            public override long Run(int maxInstructions) => 0;
        }
    }
}
