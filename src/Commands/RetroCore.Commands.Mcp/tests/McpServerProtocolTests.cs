//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json;
using RetroCore.Commands.Mcp;
using RetroCore.Commands.Mcp.Protocol;
using NUnit.Framework;

namespace RetroCore.Commands.Mcp.Tests
{
    /// <summary>Exercises the JSON-RPC / MCP dispatch in <see cref="McpServer"/> without a socket.</summary>
    [TestFixture]
    public sealed class McpServerProtocolTests
    {
        private static McpServer NewServerWithEcho()
        {
            McpServer server = new McpServer(new McpServerOptions
            {
                ServerName = "test-server",
                ServerVersion = "9.9.9",
            });
            server.AddTool(new McpTool(
                "echo",
                "Echoes the 'text' argument.",
                "{\"type\":\"object\",\"properties\":{\"text\":{\"type\":\"string\"}}}",
                args =>
                {
                    string text = args.ValueKind == JsonValueKind.Object
                        && args.TryGetProperty("text", out JsonElement t)
                            ? (t.GetString() ?? string.Empty)
                            : string.Empty;
                    return McpToolResult.Ok("echo:" + text);
                }));
            return server;
        }

        [Test]
        public void Initialize_ReturnsServerInfoAndProtocolVersion()
        {
            McpServer server = NewServerWithEcho();
            string? resp = server.HandleMessage("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{}}");

            Assert.That(resp, Is.Not.Null);
            using JsonDocument doc = JsonDocument.Parse(resp!);
            JsonElement result = doc.RootElement.GetProperty("result");
            Assert.That(doc.RootElement.GetProperty("id").GetInt32(), Is.EqualTo(1));
            Assert.That(result.GetProperty("protocolVersion").GetString(), Is.EqualTo(McpProtocol.DefaultProtocolVersion));
            Assert.That(result.GetProperty("serverInfo").GetProperty("name").GetString(), Is.EqualTo("test-server"));
            Assert.That(result.GetProperty("serverInfo").GetProperty("version").GetString(), Is.EqualTo("9.9.9"));
            Assert.That(result.GetProperty("capabilities").TryGetProperty("tools", out _), Is.True);
        }

        [Test]
        public void Initialize_EchoesClientProtocolVersion()
        {
            McpServer server = NewServerWithEcho();
            string? resp = server.HandleMessage(
                "{\"jsonrpc\":\"2.0\",\"id\":\"abc\",\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\"}}");

            using JsonDocument doc = JsonDocument.Parse(resp!);
            Assert.That(doc.RootElement.GetProperty("id").GetString(), Is.EqualTo("abc"));
            Assert.That(doc.RootElement.GetProperty("result").GetProperty("protocolVersion").GetString(),
                Is.EqualTo("2025-06-18"));
        }

        [Test]
        public void ToolsList_ListsRegisteredTool()
        {
            McpServer server = NewServerWithEcho();
            string? resp = server.HandleMessage("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}");

            using JsonDocument doc = JsonDocument.Parse(resp!);
            JsonElement tools = doc.RootElement.GetProperty("result").GetProperty("tools");
            Assert.That(tools.GetArrayLength(), Is.EqualTo(1));
            Assert.That(tools[0].GetProperty("name").GetString(), Is.EqualTo("echo"));
            // inputSchema must be a JSON object, not a string.
            Assert.That(tools[0].GetProperty("inputSchema").ValueKind, Is.EqualTo(JsonValueKind.Object));
        }

        [Test]
        public void ToolsCall_InvokesHandler()
        {
            McpServer server = NewServerWithEcho();
            string? resp = server.HandleMessage(
                "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"echo\",\"arguments\":{\"text\":\"hi\"}}}");

            using JsonDocument doc = JsonDocument.Parse(resp!);
            JsonElement result = doc.RootElement.GetProperty("result");
            Assert.That(result.GetProperty("isError").GetBoolean(), Is.False);
            JsonElement content = result.GetProperty("content");
            Assert.That(content[0].GetProperty("type").GetString(), Is.EqualTo("text"));
            Assert.That(content[0].GetProperty("text").GetString(), Is.EqualTo("echo:hi"));
        }

        [Test]
        public void ToolsCall_UnknownTool_ReturnsError()
        {
            McpServer server = NewServerWithEcho();
            string? resp = server.HandleMessage(
                "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\",\"params\":{\"name\":\"nope\"}}");

            using JsonDocument doc = JsonDocument.Parse(resp!);
            Assert.That(doc.RootElement.TryGetProperty("error", out JsonElement err), Is.True);
            Assert.That(err.GetProperty("code").GetInt32(), Is.EqualTo(McpProtocol.ErrorInvalidParams));
        }

        [Test]
        public void UnknownMethod_ReturnsMethodNotFound()
        {
            McpServer server = NewServerWithEcho();
            string? resp = server.HandleMessage("{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"bogus\"}");

            using JsonDocument doc = JsonDocument.Parse(resp!);
            Assert.That(doc.RootElement.GetProperty("error").GetProperty("code").GetInt32(),
                Is.EqualTo(McpProtocol.ErrorMethodNotFound));
        }

        [Test]
        public void Notification_ReturnsNull()
        {
            McpServer server = NewServerWithEcho();
            string? resp = server.HandleMessage("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");
            Assert.That(resp, Is.Null);
        }

        [Test]
        public void Ping_ReturnsEmptyResult()
        {
            McpServer server = NewServerWithEcho();
            string? resp = server.HandleMessage("{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"ping\"}");

            using JsonDocument doc = JsonDocument.Parse(resp!);
            Assert.That(doc.RootElement.GetProperty("result").ValueKind, Is.EqualTo(JsonValueKind.Object));
        }

        [Test]
        public void ParseError_ReturnsParseErrorWithNullId()
        {
            McpServer server = NewServerWithEcho();
            string? resp = server.HandleMessage("{ this is not json ");

            using JsonDocument doc = JsonDocument.Parse(resp!);
            Assert.That(doc.RootElement.GetProperty("id").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(doc.RootElement.GetProperty("error").GetProperty("code").GetInt32(),
                Is.EqualTo(McpProtocol.ErrorParse));
        }

        [Test]
        public void ThrowingTool_ReportedAsToolErrorNotProtocolError()
        {
            McpServer server = new McpServer();
            server.AddTool(new McpTool("boom", "throws", "{\"type\":\"object\",\"properties\":{}}",
                _ => throw new System.InvalidOperationException("kaboom")));

            string? resp = server.HandleMessage(
                "{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"tools/call\",\"params\":{\"name\":\"boom\"}}");

            using JsonDocument doc = JsonDocument.Parse(resp!);
            JsonElement result = doc.RootElement.GetProperty("result");
            Assert.That(result.GetProperty("isError").GetBoolean(), Is.True);
            Assert.That(result.GetProperty("content")[0].GetProperty("text").GetString(), Does.Contain("kaboom"));
        }
    }
}
