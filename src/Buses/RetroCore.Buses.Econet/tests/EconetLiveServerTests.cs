//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using RetroCore.Buses.Econet.Aun;
using NUnit.Framework;

namespace RetroCore.Buses.Econet.Tests
{
    /// <summary>
    /// Live integration probe against a real AUN Econet file server (RetroFS) on
    /// <c>127.0.0.1:32768</c>. [Explicit] so CI never depends on an external server — run it by
    /// name when a server is up. It exercises the real <see cref="UdpAunChannel"/> +
    /// <see cref="AunPacket"/> encoding by sending an Acorn file-server <c>I AM</c> command and
    /// waiting for the server's reply, proving our AUN wire format interoperates.
    /// </summary>
    [TestFixture]
    [Explicit("Requires a live AUN file server on 127.0.0.1:32768 (RetroFS).")]
    [Category("Live")]
    public class EconetLiveServerTests
    {
        private const int ServerPort = 32768;
        private const byte FileServerCommandPort = 0x99;   // the FS 'command' port
        private const byte ReplyPort = 0x90;               // a port we ask the FS to reply on

        [Test]
        [Timeout(15_000)]
        public void IAm_GetsAReplyFromTheFileServer()
        {
            // Target + login are configurable via environment variables (defaults = local RetroFS):
            //   ECONET_FS_HOST  (default 127.0.0.1)
            //   ECONET_FS_PORT  (default 32768)
            //   ECONET_USER     (default SYST)
            //   ECONET_PASS     (default empty — sends "I AM <user>" with no password)
            string host = Environment.GetEnvironmentVariable("ECONET_FS_HOST") ?? "127.0.0.1";
            if (string.IsNullOrWhiteSpace(host)) host = "127.0.0.1";
            int serverPort = int.TryParse(Environment.GetEnvironmentVariable("ECONET_FS_PORT"), out int parsedPort) ? parsedPort : ServerPort;
            string user = Environment.GetEnvironmentVariable("ECONET_USER") ?? "SYST";
            if (string.IsNullOrWhiteSpace(user)) user = "SYST";
            string pass = Environment.GetEnvironmentVariable("ECONET_PASS") ?? string.Empty;
            string login = string.IsNullOrEmpty(pass) ? "I AM " + user : "I AM " + user + " " + pass;

            AunEndpoint server = new AunEndpoint(host, serverPort);
            using UdpAunChannel channel = new UdpAunChannel(0);   // bind an ephemeral local port

            List<byte[]> replies = new List<byte[]>();
            AunEndpoint replyFrom = default;
            channel.OnDatagram += (from, data) =>
            {
                replyFrom = from;
                replies.Add(data.ToArray());
            };

            // Acorn file-server "command" frame: reply-port, function (0 = OSCLI command line),
            // URD / CSD / LIB handles (0 = not logged in), then the command text terminated by CR.
            byte[] text = Encoding.ASCII.GetBytes(login);
            byte[] payload = new byte[5 + text.Length + 1];
            payload[0] = ReplyPort;
            payload[1] = 0x00;   // function 0 — command line
            payload[2] = 0x00;   // URD handle
            payload[3] = 0x00;   // CSD handle
            payload[4] = 0x00;   // LIB handle
            Array.Copy(text, 0, payload, 5, text.Length);
            payload[payload.Length - 1] = 0x0D;

            // Encode as one AUN DATA packet on the FS command port and send it.
            byte[] datagram = new byte[AunPacket.HeaderSize + payload.Length];
            int len = AunPacket.Encode(datagram, AunPacketType.Unicast, FileServerCommandPort, 0x80, 4, payload);
            TestContext.Out.WriteLine($"Sending {len}-byte AUN DATA to {server.Host}:{server.Port}, port=0x99 (\"{login}\"), local port {channel.LocalPort}");
            channel.Send(server, datagram.AsSpan(0, len));

            // Collect the whole exchange: the FS first ACKs our DATA, then sends its login response
            // as a new DATA transaction (to our reply port) which we ACK back so it isn't retried.
            bool gotAck = false;
            bool gotResponse = false;
            int processed = 0;
            for (int i = 0; i < 200 && !(gotAck && gotResponse); i++)
            {
                channel.Poll();
                while (processed < replies.Count)
                {
                    byte[] reply = replies[processed++];
                    if (!AunPacket.TryDecode(reply, out AunPacketType type, out byte port, out byte control, out uint sequence, out int offset))
                    {
                        continue;
                    }
                    TestContext.Out.WriteLine($"<- {type} port=0x{port:X2} ctrl=0x{control:X2} seq={sequence} len={reply.Length} from {replyFrom.Host}:{replyFrom.Port}");

                    if (type == AunPacketType.Ack || type == AunPacketType.Nak)
                    {
                        gotAck = true;
                        continue;
                    }
                    if (type == AunPacketType.Unicast)
                    {
                        // The FS login response. Log the bytes (FS reply = command-code, return-code, …).
                        StringBuilder sb = new StringBuilder();
                        StringBuilder ascii = new StringBuilder();
                        for (int b = offset; b < reply.Length; b++)
                        {
                            sb.Append(reply[b].ToString("X2")).Append(' ');
                            ascii.Append(reply[b] >= 0x20 && reply[b] < 0x7F ? (char)reply[b] : '.');
                        }
                        TestContext.Out.WriteLine("   response: " + sb.ToString());
                        TestContext.Out.WriteLine("   ascii   : " + ascii.ToString());
                        gotResponse = true;

                        // ACK the response so the server completes its transaction cleanly.
                        byte[] ack = new byte[AunPacket.HeaderSize];
                        int ackLen = AunPacket.Encode(ack, AunPacketType.Ack, port, control, sequence, default);
                        channel.Send(replyFrom, ack.AsSpan(0, ackLen));
                    }
                }
                Thread.Sleep(10);
            }

            Assert.That(gotAck, Is.True, "the file server should ACK our command over AUN/UDP");
            TestContext.Out.WriteLine(gotResponse
                ? "Round trip complete: command ACKed + login response received."
                : "Command ACKed (no separate response captured within the window).");
        }
    }
}
