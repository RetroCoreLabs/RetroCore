//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using RetroCore.Commands.Abstractions;
using RetroCore.Common;
using RetroCore.CPU.ND100.OldFramework.Machine;

namespace RetroCore.Machines.ND100
{
    /// <content>
    /// The connection commands of the old ND-100 debugger: <c>connection list</c>,
    /// <c>connection servers</c>, <c>connection drop</c> and <c>connection trace</c>
    /// (short: <c>conn ...</c>). They show and steer the terminal lines of the machine.
    /// </content>
    public sealed partial class ND100CommandModule
    {
        // The connection managers whose trace event already writes trace lines. One entry per
        // machine, so a second machine gets its own lines (the old debugger kept one yes/no
        // for all machines and never listened to a second one).
        private static readonly ConditionalWeakTable<ConnectionManager, ConnectionTraceWriter> ConnectionTraceWriters = new();

        /// <summary>
        /// Show all device connections with stats.
        /// Command: connection list (alias: conn list)
        /// </summary>
        /// <param name="ctx">Context.</param>
        [Command("nd100.connection-list", Description = "Show all terminal connections of the ND-100 with their counters.", Aliases = new[] { "connection.list", "conn.list" })]
        public void ConnectionList(ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            DeviceConnectionInfo[] connections = machine.ConnectionManager.GetAllConnections();

            ctx.Output.WriteLine("");
            if (connections.Length == 0)
            {
                ctx.Output.WriteLine("No connections registered");
                ctx.Output.WriteLine("Use 'device add TERM' to add terminals");
                ctx.Output.WriteLine("");
                return;
            }

            ctx.Output.WriteLine($"{"ID",-5} {"Device Name",-25} {"Type",-12} {"Status",-12} {"Remote",-18} {"Sent",-9} {"Recv",-9} {"Duration",-10} {"Trace",-5}");
            ctx.Output.WriteLine(new string('─', 108));

            for (int i = 0; i < connections.Length; i++)
            {
                DeviceConnectionInfo c = connections[i];
                string typeStr = FormatConnectionType(c.ConnectionType, c.TcpPort);
                string statusStr = c.IsConnected ? "Connected" : "Waiting";
                if (c.ConnectionType == ConnectionType.VirtualConsole)
                    statusStr = "Active";
                string remoteStr = c.RemoteEndpoint ?? "-";
                string sentStr = FormatByteCount(c.BytesSent);
                string recvStr = FormatByteCount(c.BytesReceived);
                string durationStr = c.IsConnected && c.ConnectedDuration.TotalSeconds > 0
                    ? FormatDuration(c.ConnectedDuration)
                    : "-";
                string traceStr = c.TraceEnabled ? "On" : "Off";

                ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{c.DeviceId,-5} {TruncateName(c.DeviceName, 25),-25} {typeStr,-12} {statusStr,-12} {remoteStr,-18} {sentStr,-9} {recvStr,-9} {durationStr,-10} {traceStr,-5}"));
            }

            ctx.Output.WriteLine(new string('─', 108));
            ctx.Output.WriteLine("Total: " + connections.Length.ToString(CultureInfo.InvariantCulture) + " device(s)");
            ctx.Output.WriteLine("");
        }

        /// <summary>
        /// Show TCP server status.
        /// Command: connection servers (alias: conn servers)
        /// </summary>
        /// <param name="ctx">Context.</param>
        [Command("nd100.connection-servers", Description = "Show the TCP servers of the ND-100: port, name, connections, lines.", Aliases = new[] { "connection.servers", "conn.servers" })]
        public void ConnectionServers(ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            TcpServerInfo[] servers = machine.ConnectionManager.GetTcpServers();

            ctx.Output.WriteLine("");
            if (servers.Length == 0)
            {
                ctx.Output.WriteLine("No TCP servers running");
                ctx.Output.WriteLine("Use 'tcp start <port>' to start a server");
                ctx.Output.WriteLine("");
                return;
            }

            ctx.Output.WriteLine($"{"Port",-8} {"Name",-22} {"Connections",-14} {"Max",-6} {"Devices",-10}");
            ctx.Output.WriteLine(new string('─', 62));

            for (int i = 0; i < servers.Length; i++)
            {
                TcpServerInfo s = servers[i];
                ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{s.Port,-8} {TruncateName(s.Name, 22),-22} {s.ActiveConnections,-14} {s.MaxConnections,-6} {s.AssignedDeviceCount,-10}"));
            }

            ctx.Output.WriteLine(new string('─', 62));
            ctx.Output.WriteLine("");
        }

        /// <summary>
        /// Force-disconnect a specific device.
        /// Command: connection drop &lt;deviceId&gt;
        /// </summary>
        /// <param name="deviceId">The number of the device, as <c>connection list</c> shows it.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd100.connection-drop", Description = "Close one terminal connection of the ND-100 by force.", Aliases = new[] { "connection.drop", "conn.drop" })]
        public void ConnectionDrop(
            [Arg(Name = "deviceId", Description = "The number of the device, as 'connection list' shows it.", Required = false)] string? deviceId,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            string idText = (deviceId ?? string.Empty).Trim();
            if (idText.Length == 0)
            {
                ctx.Output.WriteError("Usage: connection drop <deviceId>");
                ctx.Output.WriteLine("Use 'connection list' to see device IDs");
                return;
            }

            if (!int.TryParse(idText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id))
            {
                ctx.Output.WriteError("Invalid device ID '" + idText + "'");
                return;
            }

            DeviceConnectionInfo info = machine.ConnectionManager.GetConnection(id);
            if (info == null)
            {
                ctx.Output.WriteError("No device with ID " + id.ToString(CultureInfo.InvariantCulture));
                return;
            }

            if (!info.IsConnected)
            {
                ctx.Output.WriteLine("Device " + info.DeviceName + " is not connected");
                return;
            }

            bool success = machine.ConnectionManager.DisconnectDevice(id);
            if (success)
            {
                ctx.Output.WriteLine("Disconnected: " + info.DeviceName);
            }
            else
            {
                ctx.Output.WriteError("Failed to disconnect device " + id.ToString(CultureInfo.InvariantCulture));
            }
        }

        /// <summary>
        /// Toggle live trace on a device.
        /// Command: connection trace &lt;deviceId&gt; [on|off]
        /// </summary>
        /// <param name="deviceId">The number of the device, as <c>connection list</c> shows it.</param>
        /// <param name="onOff"><c>on</c> or <c>off</c>; without it the trace is switched over.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// The trace lines come while the machine runs, long after this command is done, so they
        /// go where the old debugger's lines went: to the debugger output of the log.
        /// </remarks>
        [Command("nd100.connection-trace", Description = "Show the bytes of one terminal connection of the ND-100 live, in hex and as text.", Aliases = new[] { "connection.trace", "conn.trace" })]
        public void ConnectionTrace(
            [Arg(Name = "deviceId", Description = "The number of the device, as 'connection list' shows it.", Required = false)] string? deviceId,
            [Arg(Name = "onOff", Description = "'on' or 'off'. Without it the trace is switched over.", Required = false)] string? onOff,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            string idText = (deviceId ?? string.Empty).Trim();
            if (idText.Length == 0)
            {
                ctx.Output.WriteError("Usage: connection trace <deviceId> [on|off]");
                ctx.Output.WriteLine("Toggles trace if on/off not specified");
                ctx.Output.WriteLine("Use 'connection list' to see device IDs");
                return;
            }

            if (!int.TryParse(idText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id))
            {
                ctx.Output.WriteError("Invalid device ID '" + idText + "'");
                return;
            }

            ConnectionManager connections = machine.ConnectionManager;
            DeviceConnectionInfo info = connections.GetConnection(id);
            if (info == null)
            {
                ctx.Output.WriteError("No device with ID " + id.ToString(CultureInfo.InvariantCulture));
                return;
            }

            bool enable;
            string word = (onOff ?? string.Empty).Trim();
            if (word.Length > 0)
            {
                string lower = word.ToLowerInvariant();
                if (lower == "on" || lower == "1" || lower == "true")
                    enable = true;
                else if (lower == "off" || lower == "0" || lower == "false")
                    enable = false;
                else
                {
                    ctx.Output.WriteError("Expected 'on' or 'off', got '" + word + "'");
                    return;
                }
            }
            else
            {
                // Toggle
                enable = !connections.IsTraceEnabled(id);
            }

            if (enable)
            {
                connections.EnableTrace(id);
                ctx.Output.WriteLine("Trace ON for " + info.DeviceName + " (ID " + id.ToString(CultureInfo.InvariantCulture) + ")");

                // Subscribe to trace events if not already done
                ConnectionTraceWriters.GetValue(connections, static manager => new ConnectionTraceWriter(manager));
            }
            else
            {
                connections.DisableTrace(id);
                ctx.Output.WriteLine("Trace OFF for " + info.DeviceName + " (ID " + id.ToString(CultureInfo.InvariantCulture) + ")");
            }
        }

        // ========== HELPER METHODS ==========

        private static string FormatConnectionType(ConnectionType type, int tcpPort)
        {
            switch (type)
            {
                case ConnectionType.VirtualConsole: return "Console";
                case ConnectionType.TcpServer: return tcpPort > 0 ? "TCP:" + tcpPort.ToString(CultureInfo.InvariantCulture) : "TCP";
                case ConnectionType.TcpClient: return "Client";
                case ConnectionType.Serial: return "Serial";
                case ConnectionType.Disconnected: return "Disconnected";
                default: return type.ToString();
            }
        }

        private static string FormatByteCount(long bytes)
        {
            if (bytes < 1024)
                return bytes.ToString(CultureInfo.InvariantCulture);
            if (bytes < 1024 * 1024)
                return (bytes / 1024.0).ToString("F1", CultureInfo.InvariantCulture) + "K";
            return (bytes / (1024.0 * 1024.0)).ToString("F1", CultureInfo.InvariantCulture) + "M";
        }

        private static string FormatDuration(TimeSpan ts)
        {
            if (ts.TotalDays >= 1)
                return string.Create(CultureInfo.InvariantCulture, $"{(int)ts.TotalDays}d {ts.Hours:D2}:{ts.Minutes:D2}");
            return string.Create(CultureInfo.InvariantCulture, $"{ts.Hours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}");
        }

        private static string TruncateName(string name, int maxLen)
        {
            if (string.IsNullOrEmpty(name)) return "";
            if (name.Length <= maxLen) return name;
            return name.Substring(0, maxLen - 3) + "...";
        }

        /// <summary>
        /// Writes one line to the debugger output for each piece of data a traced connection
        /// sends or receives: the device, the direction, the bytes in hex and as text.
        /// </summary>
        private sealed class ConnectionTraceWriter
        {
            private readonly ConnectionManager _connections;

            public ConnectionTraceWriter(ConnectionManager connections)
            {
                _connections = connections;
                connections.OnConnectionTrace += HandleConnectionTrace;
            }

            /// <summary>
            /// Handle trace data from ConnectionManager: format as hex + ASCII dump.
            /// </summary>
            private void HandleConnectionTrace(int deviceId, TraceDirection direction, byte[] data, int length)
            {
                Logger.Dbg(FormatConnectionTrace(_connections.GetConnection(deviceId)?.DeviceName, deviceId, direction, data, length));
            }
        }

        /// <summary>
        /// The trace line for one piece of data: at most 32 bytes are shown, and how many more
        /// there were is told at the end.
        /// </summary>
        /// <param name="name">The device's name; null when the device is not known.</param>
        /// <param name="deviceId">The device's number.</param>
        /// <param name="direction">Sent by the machine, or received by it.</param>
        /// <param name="data">The bytes.</param>
        /// <param name="length">How many of them count.</param>
        /// <returns>The line.</returns>
        internal static string FormatConnectionTrace(string? name, int deviceId, TraceDirection direction, byte[] data, int length)
        {
            string deviceName = name ?? "ID:" + deviceId.ToString(CultureInfo.InvariantCulture);

            // Truncate long device names for trace output
            if (deviceName.Length > 12)
                deviceName = deviceName.Substring(0, 12);

            string dirStr = direction == TraceDirection.Send ? "SEND" : "RECV";

            // Build hex dump
            int displayLen = length;
            if (displayLen > 32) displayLen = 32; // Limit to 32 bytes per trace line

            // Hex part
            char[] hexChars = new char[displayLen * 3];
            for (int i = 0; i < displayLen; i++)
            {
                byte b = data[i];
                hexChars[i * 3] = HexChar(b >> 4);
                hexChars[i * 3 + 1] = HexChar(b & 0x0F);
                hexChars[i * 3 + 2] = ' ';
            }
            string hexStr = new string(hexChars, 0, displayLen * 3);

            // ASCII part
            char[] asciiChars = new char[displayLen];
            for (int i = 0; i < displayLen; i++)
            {
                byte b = data[i];
                asciiChars[i] = (b >= 0x20 && b <= 0x7E) ? (char)b : '.';
            }
            string asciiStr = new string(asciiChars, 0, displayLen);

            string truncated = length > 32 ? "... (+" + (length - 32).ToString(CultureInfo.InvariantCulture) + ")" : "";

            return "[" + deviceName + " " + dirStr + "] " + hexStr + "| " + asciiStr + truncated;
        }

        private static char HexChar(int nibble)
        {
            return nibble < 10 ? (char)('0' + nibble) : (char)('A' + nibble - 10);
        }
    }
}
