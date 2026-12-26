//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using RetroCore.Commands.Mcp.Protocol;
using RetroCore.Commands.Mcp.Transport;

namespace RetroCore.Commands.Mcp
{
    /// <summary>
    /// Synchronous Model Context Protocol server. Holds a tool registry and
    /// speaks JSON-RPC 2.0; <see cref="StartTcp(int)"/> binds the newline-delimited
    /// TCP transport so an LLM can connect and call the registered tools.
    /// </summary>
    /// <remarks>
    /// The registry is mutated only before the server starts (the host adds its
    /// tools, typically via <see cref="CliMcpBridge"/>, then calls
    /// <see cref="StartTcp(int)"/>); it is read-only while serving, so
    /// <see cref="HandleMessage"/> needs no lock. <see cref="HandleMessage"/> is
    /// public so tests can exercise the protocol without a socket.
    /// </remarks>
    public sealed class McpServer : IDisposable
    {
        private readonly McpServerOptions _options;
        private readonly Dictionary<string, McpTool> _tools = new Dictionary<string, McpTool>(StringComparer.Ordinal);
        private readonly List<McpTool> _toolOrder = new List<McpTool>();
        private McpTcpServerTransport? _transport;
        private bool _disposed;

        /// <summary>Construct a server with default options.</summary>
        public McpServer() : this(new McpServerOptions()) { }

        /// <summary>Construct a server.</summary>
        /// <param name="options">Server identity / instructions. Must not be null.</param>
        public McpServer(McpServerOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }

        /// <summary>Port the TCP transport bound to, or 0 when not started over TCP.</summary>
        public int TcpPort => _transport?.ActualPort ?? 0;

        /// <summary><see langword="true"/> while the TCP transport is accepting clients.</summary>
        public bool IsRunning => _transport?.IsRunning ?? false;

        /// <summary>
        /// Gets a value indicating whether the last start listens on every address, not only 127.0.0.1.
        /// </summary>
        public bool ListensOnAllAddresses { get; private set; }

        /// <summary>Register a tool. Call before <see cref="StartTcp(int)"/>.</summary>
        /// <param name="tool">The tool to add.</param>
        /// <exception cref="ArgumentNullException">When <paramref name="tool"/> is null.</exception>
        /// <exception cref="ArgumentException">When a tool with the same name is already registered.</exception>
        public void AddTool(McpTool tool)
        {
            if (tool == null) throw new ArgumentNullException(nameof(tool));
            if (_tools.ContainsKey(tool.Name))
                throw new ArgumentException("A tool named '" + tool.Name + "' is already registered.", nameof(tool));
            _tools.Add(tool.Name, tool);
            _toolOrder.Add(tool);
        }

        /// <summary>
        /// Bind the TCP transport on the loopback interface. Safe to call again
        /// after <see cref="Stop"/> — including on a different port — because a
        /// fresh transport is created each time. A no-op (returns the current
        /// port) when already running.
        /// </summary>
        /// <param name="port">TCP port to bind, or 0 for an OS-assigned port.</param>
        /// <returns>The actual bound port.</returns>
        public int StartTcp(int port)
        {
            return StartTcp(port, allAddresses: false);
        }

        /// <summary>
        /// Bind the TCP transport on the loopback interface, or on every address of the computer.
        /// </summary>
        /// <remarks>
        /// Every address is for a container (Docker), where the loopback address cannot be reached
        /// from outside. Anyone who reaches the port then controls the emulator and can read and
        /// write files in its data folder: there is no password.
        /// </remarks>
        /// <param name="port">
        /// TCP port to bind, or 0 for an OS-assigned port.
        /// </param>
        /// <param name="allAddresses">
        /// True to listen on every address, false for 127.0.0.1 only.
        /// </param>
        /// <returns>
        /// The actual bound port.
        /// </returns>
        public int StartTcp(int port, bool allAddresses)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(McpServer));
            if (IsRunning) return _transport!.ActualPort;
            // Recreate the transport each start so a stop/start cycle can rebind
            // a different port (the transport captures its port at construction).
            _transport?.Dispose();
            _transport = new McpTcpServerTransport(allAddresses ? IPAddress.Any : IPAddress.Loopback, port);
            ListensOnAllAddresses = allAddresses;
            _transport.Start(HandleMessage);
            return _transport.ActualPort;
        }

        /// <summary>Stop the TCP transport and close all connections.</summary>
        public void Stop() => _transport?.Stop();

        /// <summary>
        /// Process one inbound JSON-RPC line and produce the response line, or
        /// <see langword="null"/> for notifications. The transport calls this
        /// per line; tests call it directly.
        /// </summary>
        /// <param name="requestJson">Raw JSON-RPC request/notification text.</param>
        /// <returns>The JSON-RPC response, or <see langword="null"/> for a notification.</returns>
        public string? HandleMessage(string requestJson)
        {
            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(requestJson);
            }
            catch (JsonException)
            {
                return BuildError(default, hasId: false, McpProtocol.ErrorParse, "Parse error");
            }

            using (doc)
            {
                JsonElement root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    return BuildError(default, hasId: false, McpProtocol.ErrorInvalidRequest, "Request must be a JSON object");

                bool hasId = root.TryGetProperty("id", out JsonElement idElement);
                // Clone the id element so it survives past the JsonDocument's
                // dispose scope when we serialise the response below.
                JsonElement id = hasId ? idElement.Clone() : default;

                if (!root.TryGetProperty("method", out JsonElement methodElement)
                    || methodElement.ValueKind != JsonValueKind.String)
                {
                    return hasId
                        ? BuildError(id, true, McpProtocol.ErrorInvalidRequest, "Missing 'method'")
                        : null;
                }

                string method = methodElement.GetString() ?? string.Empty;
                root.TryGetProperty("params", out JsonElement paramsElement);

                // Notifications (no id) get processed but never answered.
                if (!hasId)
                {
                    // notifications/initialized and any future client notifications
                    // are accepted silently — nothing to send back.
                    return null;
                }

                switch (method)
                {
                    case McpProtocol.MethodInitialize:
                        return BuildInitializeResult(id, paramsElement);
                    case McpProtocol.MethodToolsList:
                        return BuildToolsList(id);
                    case McpProtocol.MethodToolsCall:
                        return BuildToolsCall(id, paramsElement);
                    case McpProtocol.MethodPing:
                        return BuildResult(id, _ => { /* empty object result */ });
                    default:
                        return BuildError(id, true, McpProtocol.ErrorMethodNotFound, "Method not found: " + method);
                }
            }
        }

        // ── Method handlers ───────────────────────────────────────────────

        private string BuildInitializeResult(JsonElement id, JsonElement paramsElement)
        {
            // Echo the client's requested protocol version when it sent one;
            // otherwise advertise our default. This is the polite behaviour the
            // MCP spec recommends for version negotiation.
            string protocolVersion = McpProtocol.DefaultProtocolVersion;
            if (paramsElement.ValueKind == JsonValueKind.Object
                && paramsElement.TryGetProperty("protocolVersion", out JsonElement pv)
                && pv.ValueKind == JsonValueKind.String)
            {
                string? requested = pv.GetString();
                if (!string.IsNullOrEmpty(requested)) protocolVersion = requested!;
            }

            return BuildResult(id, w =>
            {
                w.WriteString("protocolVersion", protocolVersion);

                w.WritePropertyName("capabilities");
                w.WriteStartObject();
                w.WritePropertyName("tools");
                w.WriteStartObject();          // tools capability advertised, no sub-flags
                w.WriteEndObject();
                w.WriteEndObject();

                w.WritePropertyName("serverInfo");
                w.WriteStartObject();
                w.WriteString("name", _options.ServerName);
                w.WriteString("version", _options.ServerVersion);
                w.WriteEndObject();

                if (!string.IsNullOrEmpty(_options.Instructions))
                    w.WriteString("instructions", _options.Instructions);
            });
        }

        private string BuildToolsList(JsonElement id)
        {
            return BuildResult(id, w =>
            {
                w.WritePropertyName("tools");
                w.WriteStartArray();
                for (int i = 0; i < _toolOrder.Count; i++)
                {
                    McpTool t = _toolOrder[i];
                    w.WriteStartObject();
                    w.WriteString("name", t.Name);
                    w.WriteString("description", t.Description);
                    w.WritePropertyName("inputSchema");
                    w.WriteRawValue(t.InputSchemaJson);   // raw JSON object schema
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            });
        }

        private string BuildToolsCall(JsonElement id, JsonElement paramsElement)
        {
            if (paramsElement.ValueKind != JsonValueKind.Object
                || !paramsElement.TryGetProperty("name", out JsonElement nameElement)
                || nameElement.ValueKind != JsonValueKind.String)
            {
                return BuildError(id, true, McpProtocol.ErrorInvalidParams, "tools/call requires a 'name' string");
            }

            string toolName = nameElement.GetString() ?? string.Empty;
            if (!_tools.TryGetValue(toolName, out McpTool? tool))
                return BuildError(id, true, McpProtocol.ErrorInvalidParams, "Unknown tool: " + toolName);

            // arguments is optional; pass Undefined when absent so handlers can
            // distinguish "no args" from "empty object".
            paramsElement.TryGetProperty("arguments", out JsonElement arguments);

            McpToolResult result;
            try
            {
                result = tool.Handler(arguments);
            }
            catch (Exception ex)
            {
                // A throwing handler is reported as a tool error (isError:true)
                // rather than a JSON-RPC protocol error — the model can read it.
                result = McpToolResult.Error("Tool '" + toolName + "' threw: " + ex.Message);
            }

            return BuildResult(id, w =>
            {
                w.WritePropertyName("content");
                w.WriteStartArray();
                w.WriteStartObject();
                w.WriteString("type", "text");
                w.WriteString("text", result.Text);
                w.WriteEndObject();
                w.WriteEndArray();
                w.WriteBoolean("isError", result.IsError);
            });
        }

        // ── JSON-RPC envelope writers ─────────────────────────────────────

        private static string BuildResult(JsonElement id, Action<Utf8JsonWriter> writeResultBody)
        {
            using MemoryStream ms = new MemoryStream();
            using (Utf8JsonWriter w = new Utf8JsonWriter(ms))
            {
                w.WriteStartObject();
                w.WriteString("jsonrpc", McpProtocol.JsonRpcVersion);
                WriteId(w, id, hasId: true);
                w.WritePropertyName("result");
                w.WriteStartObject();
                writeResultBody(w);
                w.WriteEndObject();
                w.WriteEndObject();
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        private static string BuildError(JsonElement id, bool hasId, int code, string message)
        {
            using MemoryStream ms = new MemoryStream();
            using (Utf8JsonWriter w = new Utf8JsonWriter(ms))
            {
                w.WriteStartObject();
                w.WriteString("jsonrpc", McpProtocol.JsonRpcVersion);
                WriteId(w, id, hasId);
                w.WritePropertyName("error");
                w.WriteStartObject();
                w.WriteNumber("code", code);
                w.WriteString("message", message);
                w.WriteEndObject();
                w.WriteEndObject();
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        private static void WriteId(Utf8JsonWriter w, JsonElement id, bool hasId)
        {
            w.WritePropertyName("id");
            // JSON-RPC ids are number, string, or null. Echo the client's id
            // verbatim; null when we never saw one (parse/invalid-request error).
            if (!hasId || id.ValueKind == JsonValueKind.Undefined || id.ValueKind == JsonValueKind.Null)
                w.WriteNullValue();
            else
                id.WriteTo(w);
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _transport?.Dispose();
        }
    }
}
