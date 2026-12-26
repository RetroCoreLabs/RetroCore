//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using RetroCore.Commands.Mcp;
using NUnit.Framework;

namespace RetroCore.Commands.Mcp.Tests
{
    /// <summary>End-to-end test over a real loopback TCP socket.</summary>
    [TestFixture]
    public sealed class McpTcpRoundTripTests
    {
        /// <summary>
        /// The listener is on 127.0.0.1 by default and on every address (0.0.0.0) when asked: read
        /// from the computer's own list of listening sockets, not from the server.
        /// </summary>
        [Test]
        [Timeout(10000)]
        public void StartTcp_AllAddresses_ListensOnEveryAddress_DefaultOnLoopbackOnly()
        {
            McpServer local = new McpServer(new McpServerOptions { ServerName = "local", ServerVersion = "1" });
            McpServer all = new McpServer(new McpServerOptions { ServerName = "all", ServerVersion = "1" });
            int localPort = local.StartTcp(0);
            int allPort = all.StartTcp(0, allAddresses: true);
            try
            {
                Assert.That(ListenerAddress(localPort), Is.EqualTo(System.Net.IPAddress.Loopback));
                Assert.That(ListenerAddress(allPort), Is.EqualTo(System.Net.IPAddress.Any));
                Assert.That(local.ListensOnAllAddresses, Is.False);
                Assert.That(all.ListensOnAllAddresses, Is.True);

                using TcpClient client = new TcpClient();
                client.Connect("127.0.0.1", allPort);
                Assert.That(client.Connected, Is.True);
            }
            finally
            {
                local.Stop();
                all.Stop();
            }
        }

        [Test]
        [Timeout(10000)]
        public void InitializeOverTcp_ReturnsServerInfo()
        {
            McpServer server = new McpServer(new McpServerOptions { ServerName = "tcp-test", ServerVersion = "1.2.3" });
            server.AddTool(new McpTool("noop", "does nothing", "{\"type\":\"object\",\"properties\":{}}",
                _ => Protocol.McpToolResult.Ok("done")));

            int port = server.StartTcp(0);   // OS-assigned loopback port
            try
            {
                using TcpClient client = new TcpClient();
                client.Connect("127.0.0.1", port);
                using NetworkStream stream = client.GetStream();

                // Send initialize, newline-framed.
                byte[] req = Encoding.UTF8.GetBytes(
                    "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{}}\n");
                stream.Write(req, 0, req.Length);
                stream.Flush();

                string line = ReadLine(stream);
                using JsonDocument doc = JsonDocument.Parse(line);
                Assert.That(doc.RootElement.GetProperty("id").GetInt32(), Is.EqualTo(1));
                Assert.That(doc.RootElement.GetProperty("result").GetProperty("serverInfo")
                    .GetProperty("name").GetString(), Is.EqualTo("tcp-test"));

                // tools/call on the registered noop tool.
                byte[] call = Encoding.UTF8.GetBytes(
                    "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"noop\"}}\n");
                stream.Write(call, 0, call.Length);
                stream.Flush();

                string line2 = ReadLine(stream);
                using JsonDocument doc2 = JsonDocument.Parse(line2);
                Assert.That(doc2.RootElement.GetProperty("result").GetProperty("content")[0]
                    .GetProperty("text").GetString(), Is.EqualTo("done"));
            }
            finally
            {
                server.Stop();
            }
        }

        private static System.Net.IPAddress? ListenerAddress(int port)
        {
            System.Net.IPEndPoint[] listeners = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
            for (int i = 0; i < listeners.Length; i++)
            {
                if (listeners[i].Port == port) return listeners[i].Address;
            }
            return null;
        }

        private static string ReadLine(NetworkStream stream)
        {
            StringBuilder sb = new StringBuilder();
            byte[] one = new byte[1];
            while (true)
            {
                int n = stream.Read(one, 0, 1);
                if (n <= 0) break;
                if (one[0] == (byte)'\n') break;
                sb.Append((char)one[0]);
            }
            return sb.ToString();
        }
    }
}
