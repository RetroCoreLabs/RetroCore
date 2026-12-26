//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using RetroCore.Machines.Base.Console;
using RetroIO.Network.Nat;
using NUnit.Framework;
using RetroIO.Protocols.Slip;

namespace RetroCore.Network.DialUp.Tests
{
    /// <summary>
    /// End to end: the real Hayes Smartmodem 2400 model dials the ISP, logs in, and SLIP bytes
    /// from the computer side reach a TCP listener on this computer through the NAT, and back.
    /// The guest's SLIP is a second <see cref="SlipLink"/>, as a guest's own SLIP driver would be.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class SlipDialUpTests
    {
        private const ulong TicksPerSecond = 115_200;
        private const uint Guest = 0x0A00020F;
        private const uint Gateway = 0x0A000202;

        private SlipDialUpService _isp = null!;
        private HayesSmartmodem2400 _modem = null!;
        private SlipLink _guestSlip = null!;
        private List<byte[]> _guestPackets = null!;
        private ulong _now;

        [SetUp]
        public void SetUp()
        {
            _guestPackets = new List<byte[]>();
            _guestSlip = new SlipLink();
            _guestSlip.OnPacket += packet => _guestPackets.Add(packet.ToArray());
            _guestSlip.OnLineOutput += bytes => TypeBytes(bytes.ToArray());
        }

        [TearDown]
        public void TearDown()
        {
            _isp?.Dispose();
        }

        [Test]
        public void LoginPrompt_ThenSlipStarts()
        {
            string greeting = Dial(loginPrompt: true);
            Assert.That(greeting, Does.EndWith("login: "), "the ISP greets right after CONNECT");
            TypeText("guest\r");
            Assert.That(Text(), Does.EndWith("guest\r\nPassword: "), "the name is echoed");
            TypeText("secret\r");
            string reply = Text();
            Assert.That(reply, Does.Not.Contain("secret"), "the password is not echoed");
            Assert.That(reply, Does.Contain("SLIP mode. Your address is 10.0.2.15"));
            Assert.That(_isp.Session!.InSlipMode, Is.True);
        }

        [Test]
        public void SlipTcp_ReachesAHostListenerAndBack()
        {
            Dial(loginPrompt: false);
            Text();
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                ushort port = (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
                SendTcp(port, 100, 0, NatPacket.TcpSyn, Array.Empty<byte>(), 536);
                byte[] synAck = WaitFor(p => p[9] == NatPacket.ProtocolTcp && (p[33] & 0x1F) == (NatPacket.TcpSyn | NatPacket.TcpAck));
                uint server = BinaryPrimitives.ReadUInt32BigEndian(synAck.AsSpan(24)) + 1;
                SendTcp(port, 101, server, NatPacket.TcpAck, Encoding.ASCII.GetBytes("ping"), 0);

                Stopwatch clock = Stopwatch.StartNew();
                while (!listener.Pending())
                {
                    Assert.That(clock.ElapsedMilliseconds, Is.LessThan(5000), "the host listener got the connection");
                    Step();
                }
                using TcpClient accepted = listener.AcceptTcpClient();
                NetworkStream stream = accepted.GetStream();
                stream.ReadTimeout = 5000;
                byte[] got = new byte[4];
                int read = 0;
                while (read < 4)
                {
                    int n = stream.Read(got, read, 4 - read);
                    Assert.That(n, Is.GreaterThan(0));
                    read += n;
                }
                Assert.That(Encoding.ASCII.GetString(got), Is.EqualTo("ping"));
                stream.Write(Encoding.ASCII.GetBytes("pong"), 0, 4);
                byte[] data = WaitFor(p => p[9] == NatPacket.ProtocolTcp && BinaryPrimitives.ReadUInt16BigEndian(p.AsSpan(2)) == 44);
                Assert.That(Encoding.ASCII.GetString(data, 40, 4), Is.EqualTo("pong"));
                Assert.That(_isp.Session!.SlipErrors, Is.EqualTo(0));
            }
            finally
            {
                listener.Stop();
            }
        }

        private string Dial(bool loginPrompt)
        {
            _isp = new SlipDialUpService(loginPrompt);
            _modem = new HayesSmartmodem2400(new IspPhoneLine(_isp), TicksPerSecond);
            _now = 1;
            _modem.SetDtr(true, _now);
            TypeText("ATE0\r");
            TypeText("ATDT5551234\r");
            Run(1000);
            string text = Text();
            Assert.That(text, Does.Contain("CONNECT 2400"));
            return text;
        }

        private void SendTcp(ushort port, uint seq, uint ack, int flags, byte[] data, ushort mss)
        {
            int header = mss != 0 ? 24 : 20;
            byte[] packet = new byte[20 + header + data.Length];
            data.CopyTo(packet, 20 + header);
            NatPacket.WriteTcp(packet.AsSpan(20), header, Guest, Gateway, 41000, port, seq, ack, (byte)flags, 4096, mss);
            NatPacket.WriteIpv4(packet, packet.Length, 1, NatPacket.ProtocolTcp, Guest, Gateway);
            _guestSlip.SendPacket(packet);
        }

        // Feeds the modem's output for the computer into the guest's SLIP, and polls the ISP.
        private void Step()
        {
            Run(1000 / 60);
            _isp.Poll();
            Span<byte> one = stackalloc byte[1];
            while (_modem.TryTakeByteForComputer(out byte b))
            {
                one[0] = b;
                _guestSlip.ReceiveFromLine(one);
            }
            Thread.Sleep(1);
        }

        private byte[] WaitFor(Predicate<byte[]> match)
        {
            Stopwatch clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 5000)
            {
                Step();
                for (int i = 0; i < _guestPackets.Count; i++)
                {
                    if (match(_guestPackets[i]))
                    {
                        byte[] p = _guestPackets[i];
                        _guestPackets.RemoveAt(i);
                        return p;
                    }
                }
            }
            Assert.Fail("no matching packet came back over SLIP within 5 s; got " + _guestPackets.Count + " others");
            return Array.Empty<byte>();
        }

        private void TypeText(string text)
        {
            TypeBytes(Encoding.ASCII.GetBytes(text));
        }

        // The computer sends at 2400 bits per second, ten bits a character.
        private void TypeBytes(byte[] bytes)
        {
            ulong charTicks = TicksPerSecond * 10 / 2400;
            for (int i = 0; i < bytes.Length; i++)
            {
                _now += charTicks;
                _modem.ReceiveFromComputer(bytes[i], 2400, _now);
                _modem.Update(_now);
            }
        }

        private void Run(int milliseconds)
        {
            ulong end = _now + (ulong)milliseconds * TicksPerSecond / 1000;
            while (_now < end)
            {
                _now += 115;
                _modem.Update(_now);
            }
        }

        private string Text()
        {
            Run(100);
            StringBuilder sb = new StringBuilder();
            while (_modem.TryTakeByteForComputer(out byte b))
            {
                sb.Append((char)b);
            }
            return sb.ToString();
        }
    }
}
