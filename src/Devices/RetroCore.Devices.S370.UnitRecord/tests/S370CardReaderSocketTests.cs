//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using NUnit.Framework;

namespace RetroCore.Devices.S370.UnitRecord.Tests
{
    /// <summary>
    /// The reader's TCP deck port, on loopback with a port the system chooses.
    /// </summary>
    [TestFixture]
    public sealed class S370CardReaderSocketTests
    {
        private UnitRecordTestRig _rig = null!;
        private S370CardReaderSocket _socket = null!;

        [SetUp]
        public void SetUp()
        {
            _rig = new UnitRecordTestRig();
            _socket = new S370CardReaderSocket(_rig.Reader3505, 0, S370CardDeckFormat.Text, IPAddress.Loopback);
            _socket.Start();
        }

        [TearDown]
        public void TearDown()
        {
            _socket.Dispose();
            _rig.Dispose();
        }

        [Test]
        public void Deck_sent_over_tcp_is_read_by_the_program_then_unit_exception()
        {
            Send("//HELLO JOB 1\n//S1 EXEC PGM=IEFBR14\n");

            // The listener hands the deck over on its own thread; tick the machine until the
            // reader's not-ready-to-ready device end arrives, with a real-time deadline.
            ulong csw = WaitForReaderStatus();
            Assert.That(UnitRecordTestRig.UnitStatus(csw), Is.EqualTo(UnitRecordTestRig.DeviceEnd));

            _rig.Ccw(0x100, S370CardReader3505.CommandReadFeed, 0x1000, UnitRecordTestRig.CC, 80);
            _rig.Ccw(0x108, 0x03, 0, 0, 1);
            _rig.Run(UnitRecordTestRig.Reader3505Address, 0x100);
            Assert.That(Text(0x1000, 13), Is.EqualTo("//HELLO JOB 1"));
            _rig.Run(UnitRecordTestRig.Reader3505Address, 0x100);
            Assert.That(Text(0x1000, 20), Is.EqualTo("//S1 EXEC PGM=IEFBR1"));

            _rig.Ccw(0x100, S370CardReader3505.CommandReadFeed, 0x1000, 0, 80);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Reader3505Address, 0x100)), Is.EqualTo(UnitRecordTestRig.UnitException));
        }

        [Test]
        public void Deck_with_a_line_over_80_characters_is_refused_and_nothing_is_loaded()
        {
            string? refused = null;
            using var done = new ManualResetEventSlim(false);
            _socket.DeckRefused += m =>
            {
                refused = m;
                done.Set();
            };

            Send(new string('X', 81) + "\n");
            Assert.That(done.Wait(5000), Is.True, "the refusal is reported");
            Assert.That(refused, Does.Contain("80 columns"));
            _rig.Tick(10_000);
            Assert.That(_rig.Reader3505.HopperCount, Is.EqualTo(0));
            Assert.That(_rig.Reader3505.Ready, Is.False);
        }

        [Test]
        public void A_port_in_use_is_refused_with_a_plain_message()
        {
            using var second = new S370CardReaderSocket(_rig.Reader3505, _socket.LocalPort, S370CardDeckFormat.Text, IPAddress.Loopback);
            var e = Assert.Throws<System.InvalidOperationException>(second.Start);
            Assert.That(e!.Message, Does.Contain("cannot be opened"));
        }

        private void Send(string text)
        {
            using var client = new TcpClient();
            client.Connect(IPAddress.Loopback, _socket.LocalPort);
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            client.GetStream().Write(bytes, 0, bytes.Length);
            client.Client.Shutdown(SocketShutdown.Send);
        }

        private ulong WaitForReaderStatus()
        {
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < 10_000)
            {
                _rig.Tick(10_000);
                if (_rig.Channels.TryTakeInterruption(0xFFFFFFFFu, out ushort addr, out ulong csw))
                {
                    Assert.That(addr, Is.EqualTo(UnitRecordTestRig.Reader3505Address));
                    return csw;
                }
            }

            Assert.Fail("no status from the reader within 10 seconds");
            return 0;
        }

        private string Text(uint at, int n)
        {
            char[] c = new char[n];
            for (int i = 0; i < n; i++)
            {
                c[i] = S370CodePage.Default.ToUnicode(_rig.Memory[at + i]);
            }

            return new string(c);
        }
    }
}
