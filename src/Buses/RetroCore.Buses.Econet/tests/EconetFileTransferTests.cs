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
    /// Live end-to-end file-transfer against a real AUN file server (RetroFS): logs in, uploads a
    /// file, lists the directory, downloads it back, and verifies the bytes round-trip — all driving
    /// the real Acorn file-server protocol (login, save = 0x01, examine = 0x03, load = 0x02 with bulk
    /// transfer) over our <see cref="UdpAunChannel"/> + <see cref="AunPacket"/>. [Explicit] so CI
    /// never depends on the server.
    /// </summary>
    /// <remarks>
    /// Defaults target a local RetroFS with SYST/mypassword. Override via <c>ECONET_FS_HOST</c>,
    /// <c>ECONET_FS_PORT</c>, <c>ECONET_USER</c>, <c>ECONET_PASS</c>, <c>ECONET_FILE</c>. Protocol
    /// mirrors RetroFS's own server handlers (FileIoCommandHandler / BulkTransferHandler).
    /// </remarks>
    [TestFixture]
    [Explicit("Requires a live RetroFS server on 127.0.0.1:32768 with user SYST/mypassword.")]
    [Category("Live")]
    public class EconetFileTransferTests
    {
        private const byte FsPort = 0x99;       // file-server command port
        private const byte ReplyPort = 0x90;    // command replies come here
        private const byte LoadDataPort = 0x91; // the FS streams downloaded data here
        private const byte SaveAckPort = 0x92;  // the FS acks upload chunks here

        private const byte OpOsCli = 0x00;
        private const byte OpSave = 0x01;
        private const byte OpLoad = 0x02;
        private const byte OpExamine = 0x03;
        private const byte LoginSuccessCode = 0x05;

        private readonly Queue<Pkt> _inbox = new Queue<Pkt>();
        private UdpAunChannel _ch = null!;
        private AunEndpoint _server;
        private uint _seq;
        private byte _urd, _cwd, _lib;

        [Test]
        [Timeout(30_000)]
        public void Login_Upload_Dir_Download_RoundTrip()
        {
            string host = Env("ECONET_FS_HOST", "127.0.0.1");
            int port = int.TryParse(Environment.GetEnvironmentVariable("ECONET_FS_PORT"), out int pp) ? pp : 32768;
            string user = Env("ECONET_USER", "SYST");
            string pass = Environment.GetEnvironmentVariable("ECONET_PASS") ?? "mypassword";
            string file = Env("ECONET_FILE", "RCTEST");

            byte[] content = Ascii("RetroCore <-> RetroFS round trip over real Econet AUN/UDP. OK!\r");

            _server = new AunEndpoint(host, port);
            _ch = new UdpAunChannel(0);
            _ch.OnDatagram += OnDatagram;

            try
            {
                // Clear any stale session for this station (a previous run may still be logged in).
                SendCommand(OpOsCli, 0, 0, 0, Ascii("BYE\r"));
                WaitNonAck(1500, out _);

                Login(user, pass);
                Upload(file, content);
                Dir(".");
                byte[] got = Download(file);

                string text = Encoding.ASCII.GetString(got);
                TestContext.Out.WriteLine($"downloaded {got.Length} bytes: \"{text.Replace("\r", "\\r")}\"");
                Assert.That(got, Is.EqualTo(content), "the downloaded file did not match what we uploaded");
                TestContext.Out.WriteLine("ROUND TRIP VERIFIED — upload and download bytes match.");
            }
            finally
            {
                _ch.OnDatagram -= OnDatagram;
            }
        }

        /// <summary>Releases the UDP channel after each test.</summary>
        [TearDown]
        public void TearDown()
        {
            _ch?.Dispose();
        }

        // ── operations ───────────────────────────────────────────────────────────────

        private void Login(string user, string pass)
        {
            string login = "I AM " + Pad(user, 10) + " " + Pad(pass, 10) + "\r";
            TestContext.Out.WriteLine($"login: \"{login.TrimEnd()}\"");
            SendCommand(OpOsCli, 0, 0, 0, Ascii(login));
            Assert.That(WaitNonAck(5000, out Pkt reply), Is.True, "no login reply");
            if (reply.Payload.Length < 5 || reply.Payload[0] != LoginSuccessCode)
            {
                Assert.Fail("login refused: " + Describe(reply));
            }
            _urd = reply.Payload[2];
            _cwd = reply.Payload[3];
            _lib = reply.Payload[4];
            TestContext.Out.WriteLine($"logged in — urd=0x{_urd:X2} cwd=0x{_cwd:X2} lib=0x{_lib:X2}");
        }

        private void Upload(string file, byte[] data)
        {
            // Save command params: [ackPort, length(3 LE), filename, CR].
            List<byte> args = new List<byte>
            {
                SaveAckPort,
                (byte)data.Length,
                (byte)(data.Length >> 8),
                (byte)(data.Length >> 16),
            };
            args.AddRange(Ascii(file + "\r"));
            SendCommand(OpSave, _urd, _cwd, _lib, args.ToArray());

            // Reply: SaveSetup = [0, 0, bulkPort, 0x00, 0x05].
            Assert.That(WaitNonAck(5000, out Pkt setup), Is.True, "no save-setup reply");
            if (setup.Payload.Length < 3 || setup.Payload[1] != 0)
            {
                Assert.Fail("upload refused for " + file + ": " + Describe(setup));
            }
            byte bulkPort = setup.Payload[2];
            TestContext.Out.WriteLine($"uploading {data.Length} bytes to \"{file}\" via bulk port 0x{bulkPort:X2}");

            // Stream the data to the bulk port (one chunk; the file is small).
            _seq++;
            SendRaw(AunPacketType.Unicast, bulkPort, _seq, data);

            // The FS replies [0,0] on ReplyPort when the upload completes (or on SaveAckPort per chunk).
            bool complete = false;
            int guard = 0;
            while (!complete && guard++ < 500)
            {
                if (!WaitAny(5000, out Pkt p))
                {
                    break;
                }
                if (p.Type == AunPacketType.Ack)
                {
                    continue;
                }
                if (p.Port == ReplyPort && p.Payload.Length >= 2 && p.Payload[0] == 0 && p.Payload[1] == 0)
                {
                    complete = true;
                }
                else if (p.Port == SaveAckPort)
                {
                    SendAck(p.Sequence);   // intermediate per-chunk ack
                }
            }
            Assert.That(complete, Is.True, "upload did not complete (no final reply from the server)");
            TestContext.Out.WriteLine("upload complete.");
        }

        private void Dir(string path)
        {
            List<byte> args = new List<byte> { 0, 0, 0xFF };
            args.AddRange(Ascii(path + "\r"));
            SendCommand(OpExamine, _urd, _cwd, _lib, args.ToArray());
            if (!WaitNonAck(5000, out Pkt reply))
            {
                TestContext.Out.WriteLine("dir: (no reply)");
                return;
            }
            if (reply.Payload.Length > 1 && reply.Payload[1] != 0)
            {
                TestContext.Out.WriteLine("dir " + path + ": " + Describe(reply));
                return;
            }
            int examined = reply.Payload.Length > 2 ? reply.Payload[2] : 0;
            TestContext.Out.WriteLine($"dir \"{path}\" — {examined} entr{(examined == 1 ? "y" : "ies")}:");
            for (int i = 0; i < examined; i++)
            {
                int off = 4 + i * 27;
                if (off + 10 > reply.Payload.Length)
                {
                    break;
                }
                string name = Encoding.ASCII.GetString(reply.Payload, off, 10).TrimEnd();
                int size = (off + 27 <= reply.Payload.Length)
                    ? reply.Payload[off + 24] | (reply.Payload[off + 25] << 8) | (reply.Payload[off + 26] << 16)
                    : 0;
                TestContext.Out.WriteLine($"   {name,-12} {size} bytes");
            }
        }

        private byte[] Download(string file)
        {
            List<byte> args = new List<byte> { LoadDataPort };
            args.AddRange(Ascii(file + "\r"));
            uint loadSeq = SendCommand(OpLoad, _urd, _cwd, _lib, args.ToArray());

            Assert.That(WaitNonAck(5000, out Pkt meta), Is.True, "no load metadata reply");
            if (meta.Payload.Length > 1 && meta.Payload[1] != 0)
            {
                Assert.Fail("download failed for " + file + ": " + Describe(meta));
            }
            int expected = meta.Payload.Length >= 13
                ? meta.Payload[10] | (meta.Payload[11] << 8) | (meta.Payload[12] << 16)
                : 0;
            TestContext.Out.WriteLine($"downloading \"{file}\" — {expected} bytes");
            SendAck(loadSeq);

            List<byte> data = new List<byte>();
            bool done = false;
            int guard = 0;
            while (!done && guard++ < 2000)
            {
                if (!WaitAny(5000, out Pkt p))
                {
                    break;
                }
                if (p.Type == AunPacketType.Ack)
                {
                    continue;
                }
                if (p.Port == LoadDataPort)
                {
                    data.AddRange(p.Payload);
                    SendAck(p.Sequence);
                }
                else if (p.Port == ReplyPort && p.Payload.Length >= 2 && p.Payload[0] == 0 && p.Payload[1] == 0)
                {
                    done = true;
                }
            }
            return data.ToArray();
        }

        // ── transport helpers ────────────────────────────────────────────────────────

        private void OnDatagram(AunEndpoint from, ReadOnlySpan<byte> datagram)
        {
            if (!AunPacket.TryDecode(datagram, out AunPacketType type, out byte port, out byte control, out uint sequence, out int offset))
            {
                return;
            }
            _inbox.Enqueue(new Pkt { Type = type, Port = port, Control = control, Sequence = sequence, Payload = datagram.Slice(offset).ToArray() });
        }

        private uint SendCommand(byte opcode, byte urd, byte cwd, byte lib, byte[] args)
        {
            byte[] payload = new byte[5 + args.Length];
            payload[0] = ReplyPort;
            payload[1] = opcode;
            payload[2] = urd;
            payload[3] = cwd;
            payload[4] = lib;
            Array.Copy(args, 0, payload, 5, args.Length);
            _seq++;
            SendRaw(AunPacketType.Unicast, FsPort, _seq, payload);
            return _seq;
        }

        private void SendAck(uint sequence) => SendRaw(AunPacketType.Ack, ReplyPort, sequence, Array.Empty<byte>());

        private void SendRaw(AunPacketType type, byte port, uint sequence, byte[] payload)
        {
            byte[] buffer = new byte[AunPacket.HeaderSize + payload.Length];
            int len = AunPacket.Encode(buffer, type, port, 0x80, sequence, payload);
            _ch.Send(_server, buffer.AsSpan(0, len));
        }

        private bool WaitAny(int timeoutMs, out Pkt pkt)
        {
            int waited = 0;
            while (waited <= timeoutMs)
            {
                _ch.Poll();
                if (_inbox.Count > 0)
                {
                    pkt = _inbox.Dequeue();
                    return true;
                }
                Thread.Sleep(5);
                waited += 5;
            }
            pkt = default;
            return false;
        }

        private bool WaitNonAck(int timeoutMs, out Pkt pkt)
        {
            int waited = 0;
            while (waited <= timeoutMs)
            {
                if (!WaitAny(timeoutMs - waited, out pkt))
                {
                    break;
                }
                if (pkt.Type != AunPacketType.Ack)
                {
                    return true;
                }
                waited += 5;
            }
            pkt = default;
            return false;
        }

        private static string Describe(Pkt p)
        {
            StringBuilder ascii = new StringBuilder();
            for (int i = 0; i < p.Payload.Length; i++)
            {
                ascii.Append(p.Payload[i] >= 0x20 && p.Payload[i] < 0x7F ? (char)p.Payload[i] : '.');
            }
            byte b0 = p.Payload.Length > 0 ? p.Payload[0] : (byte)0;
            byte b1 = p.Payload.Length > 1 ? p.Payload[1] : (byte)0;
            return $"port=0x{p.Port:X2} [0x{b0:X2} 0x{b1:X2}] \"{ascii}\"";
        }

        private static string Env(string name, string fallback)
        {
            string? v = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrWhiteSpace(v) ? fallback : v;
        }

        private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);

        private static string Pad(string s, int n) => s.Length >= n ? s.Substring(0, n) : s.PadRight(n);

        private struct Pkt
        {
            public AunPacketType Type;
            public byte Port;
            public byte Control;
            public uint Sequence;
            public byte[] Payload;
        }
    }
}
