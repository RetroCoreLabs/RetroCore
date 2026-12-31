//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text.Json;
using RetroCore.Commands.Mcp;
using NUnit.Framework;

namespace RetroCore.Commands.Mcp.Tests
{
    /// <summary>
    /// The bridge program (<c>tools/mcp-stdio-bridge.py</c>) carries a copy of the tool list, so an assistant sees
    /// the tools before RetroCore runs. The copy must be the server's own list.
    /// </summary>
    [TestFixture]
    public sealed class StdioBridgeToolListTests
    {
        /// <summary>
        /// Name, description and arguments of every tool are the same in both, in the same order.
        /// </summary>
        [Test]
        public void TheBridgesToolList_IsTheServersToolList()
        {
            McpServer server = new McpServer();
            FakeDispatcher dispatcher = new FakeDispatcher((line, context) => new FakeResult());
            CliMcpBridge.Register(server, dispatcher, new FakeContext(new CapturingOutputSink()), marshaller: null,
                outputReader: maxLines => string.Empty);
            using JsonDocument answer = JsonDocument.Parse(server.HandleMessage("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}")!);
            JsonElement expected = answer.RootElement.GetProperty("result").GetProperty("tools");
            using JsonDocument copy = ReadBridgeList();
            JsonElement actual = copy.RootElement;

            Assert.That(actual.GetArrayLength(), Is.EqualTo(expected.GetArrayLength()), "number of tools");
            for (int i = 0; i < expected.GetArrayLength(); i++)
            {
                string name = expected[i].GetProperty("name").GetString()!;
                Assert.That(actual[i].GetProperty("name").GetString(), Is.EqualTo(name));
                Assert.That(actual[i].GetProperty("description").GetString(), Is.EqualTo(expected[i].GetProperty("description").GetString()), name);
                Assert.That(JsonElement.DeepEquals(actual[i].GetProperty("inputSchema"), expected[i].GetProperty("inputSchema")), Is.True, name + ": arguments");
            }
        }

        // The list in the Python file is written as JSON, which Python reads as well.
        private static JsonDocument ReadBridgeList()
        {
            string text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "mcp-stdio-bridge.py")).ReplaceLineEndings("\n");
            const string opening = "\nSTATIC_TOOLS = [\n";
            int start = text.IndexOf(opening, StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThanOrEqualTo(0), "the list is in the file");
            start += opening.Length - 2;
            int end = text.IndexOf("\n]\n", start, StringComparison.Ordinal);
            return JsonDocument.Parse(text.Substring(start, end + 2 - start), new JsonDocumentOptions { AllowTrailingCommas = true });
        }
    }
}
