//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using NUnit.Framework;

namespace RetroCore.Devices.S370.UnitRecord.Tests
{
    /// <summary>
    /// A printer's TCP port, as a Hercules printer defined as sockdev behaves (SDL Hyperion
    /// printer.c and sockdev.c): ready only while a client is connected, the paper sent as code
    /// page 437 text, one client at a time. Driven through the real channel subsystem.
    /// </summary>
    [TestFixture]
    public sealed class S370PrinterSocketTests
    {
        private const byte CeDe = UnitRecordTestRig.ChannelEnd | UnitRecordTestRig.DeviceEnd;
        private UnitRecordTestRig _rig = null!;
        private S370PrinterSocket _socket = null!;

        [SetUp]
        public void SetUp()
        {
            _rig = new UnitRecordTestRig();
            _socket = new S370PrinterSocket(0, IPAddress.Loopback);
            _rig.Printer.AttachSocket(_socket);
            _socket.Start();
        }

        [TearDown]
        public void TearDown()
        {
            _socket.Dispose();
            _rig.Dispose();
        }

        [Test]
        public void The_port_status_follows_listening_client_off_and_port_in_use()
        {
            Assert.That(_socket.State, Is.EqualTo(S370PrinterPortState.Listening));
            using (TcpClient client = Connect())
            {
                WaitFor(() => _socket.State == S370PrinterPortState.ClientConnected);
                Assert.That(_socket.ClientText, Does.StartWith("127.0.0.1:"));
            }

            WaitFor(() => _socket.State == S370PrinterPortState.Listening);
            Assert.That(_socket.ClientText, Is.Empty);

            // A second port on the same number cannot open: it says so, and why.
            using var second = new S370PrinterSocket(_socket.LocalPort, IPAddress.Loopback);
            Assert.Throws<InvalidOperationException>(second.Start);
            Assert.That(second.State, Is.EqualTo(S370PrinterPortState.PortInUse));
            Assert.That(second.Reason, Is.Not.Empty);
            second.SwitchOff();
            Assert.That(second.State, Is.EqualTo(S370PrinterPortState.Off));

            _socket.SwitchOff();
            Assert.That(_socket.State, Is.EqualTo(S370PrinterPortState.Off));
            _socket.Start();
            Assert.That(_socket.State, Is.EqualTo(S370PrinterPortState.Listening));
        }

        private static void WaitFor(Func<bool> condition)
        {
            var watch = Stopwatch.StartNew();
            while (!condition())
            {
                Assert.That(watch.ElapsedMilliseconds, Is.LessThan(5000), "the port status did not change within 5 seconds");
                System.Threading.Thread.Sleep(10);
            }
        }

        [Test]
        public void Printer1403_with_no_client_gives_intervention_required()
        {
            ulong csw = Print(0x09, "LOST");
            Assert.That(UnitRecordTestRig.UnitStatus(csw) & UnitRecordTestRig.UnitCheck, Is.EqualTo(UnitRecordTestRig.UnitCheck));
            Assert.That(_rig.Sense(UnitRecordTestRig.Printer1403Address, 1)[0] & S370Printer1403.SenseInterventionRequired,
                Is.EqualTo(S370Printer1403.SenseInterventionRequired));
        }

        [Test]
        public void Printer1403_a_client_connecting_makes_it_ready_and_gets_the_paper_in_code_page_437()
        {
            using TcpClient client = Connect();

            // EBCDIC 4A is the cent sign; code page 437 has it at 9B (as Hercules' default table).
            Assert.That(UnitRecordTestRig.UnitStatus(Print(0x09, "LINE 1 ¢")), Is.EqualTo(CeDe));
            Assert.That(UnitRecordTestRig.UnitStatus(Print(0x01, "ABC")), Is.EqualTo(CeDe));
            Assert.That(UnitRecordTestRig.UnitStatus(Print(0x09, "___")), Is.EqualTo(CeDe));

            byte[] expected = { (byte)'L', (byte)'I', (byte)'N', (byte)'E', (byte)' ', (byte)'1', (byte)' ', 0x9B, 0x0A,
                (byte)'A', (byte)'B', (byte)'C', 0x0D, (byte)'_', (byte)'_', (byte)'_', 0x0A };
            Assert.That(Receive(client, expected.Length), Is.EqualTo(expected));
        }

        [Test]
        public void Printer1403_goes_not_ready_when_the_client_leaves()
        {
            TcpClient client = Connect();
            client.Dispose();
            WaitForChange();
            _rig.Tick(1_000_000);

            ulong csw = Print(0x09, "LOST");
            Assert.That(UnitRecordTestRig.UnitStatus(csw) & UnitRecordTestRig.UnitCheck, Is.EqualTo(UnitRecordTestRig.UnitCheck));
            Assert.That(_rig.Printer.Ready, Is.False);
        }

        [Test]
        public void A_second_client_is_refused_while_one_is_connected()
        {
            var problems = new List<string>();
            _socket.Problem += m => { lock (problems) { problems.Add(m); } };
            using TcpClient first = Connect();

            using var second = new TcpClient();
            second.Connect(IPAddress.Loopback, _socket.LocalPort);
            second.ReceiveTimeout = 2000;
            int n = second.GetStream().Read(new byte[1], 0, 1);
            Assert.That(n, Is.EqualTo(0), "the second connection is closed by the port");

            var deadline = Stopwatch.StartNew();
            while (deadline.ElapsedMilliseconds < 2000)
            {
                lock (problems)
                {
                    if (problems.Count > 0)
                    {
                        break;
                    }
                }
            }

            lock (problems)
            {
                Assert.That(problems, Has.Count.EqualTo(1));
                Assert.That(problems[0], Does.Contain("refused"));
            }

            Assert.That(_socket.HasClient, Is.True, "the first client is kept");
        }

        /// <summary>
        /// Connect a client and let the printer take the connect: ready, device end.
        /// </summary>
        private TcpClient Connect()
        {
            var client = new TcpClient();
            client.Connect(IPAddress.Loopback, _socket.LocalPort);
            client.ReceiveTimeout = 2000;
            WaitForChange();
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.WaitInterruption(UnitRecordTestRig.Printer1403Address)), Is.EqualTo(UnitRecordTestRig.DeviceEnd));
            Assert.That(_rig.Printer.Ready, Is.True);
            return client;
        }

        /// <summary>
        /// The connect or disconnect is queued on the port's thread; wait for it, up to 2 seconds.
        /// </summary>
        private void WaitForChange()
        {
            var deadline = Stopwatch.StartNew();
            while (!_socket.HasChange && deadline.ElapsedMilliseconds < 2000)
            {
            }

            Assert.That(_socket.HasChange, Is.True, "the port queued no change within 2 seconds");
        }

        private static byte[] Receive(TcpClient client, int count)
        {
            byte[] got = new byte[count];
            int have = 0;
            NetworkStream stream = client.GetStream();
            while (have < count)
            {
                int n = stream.Read(got, have, count - have);
                if (n == 0)
                {
                    break;
                }

                have += n;
            }

            return have == count ? got : got[..have];
        }

        /// <summary>
        /// One write command (SLI on) chained to a no-op, so the CSW carries the device end.
        /// </summary>
        private ulong Print(byte command, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                Assert.That(S370CodePage.Default.TryFromUnicode(text[i], out byte e), Is.True);
                _rig.Memory[0x1000 + (uint)i] = e;
            }

            _rig.Ccw(0x100, command, 0x1000, (byte)(UnitRecordTestRig.CC | UnitRecordTestRig.SLI), (ushort)text.Length);
            _rig.Ccw(0x108, 0x03, 0, 0, 1);
            return _rig.Run(UnitRecordTestRig.Printer1403Address, 0x100);
        }
    }
}
