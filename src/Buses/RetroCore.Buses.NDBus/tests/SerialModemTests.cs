//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.CPU.ND100.OldFramework.Machine;
using RetroCore.Buses.NDBus.Serial;
using RetroCore.Buses.NDBus;
using RetroCore.Machines.ND100.Tests.Mocks;

namespace RetroCore.Buses.NDBus.Tests
{
    /// <summary>
    /// Tests for <see cref="SerialModem"/>, the HDLC line on a host serial port (for the USB HDLC
    /// gateways). No real COM port is opened: every test runs over <see cref="FakeSerialLine"/>.
    /// </summary>
    [TestFixture]
    public class SerialModemTests
    {
        // ---------- config parsing: --serial=COMx[:baud] ----------

        [TestCase("COM10", "COM10", 115200)]
        [TestCase("COM10:115200", "COM10", 115200)]
        [TestCase("COM18:307200", "COM18", 307200)]
        [TestCase(" COM3 : 9600 ", "COM3", 9600)]
        [TestCase("/dev/ttyACM0", "/dev/ttyACM0", 115200)]
        [TestCase("/dev/ttyUSB1:57600", "/dev/ttyUSB1", 57600)]
        public void TryParseSpec_Accepts(string spec, string expectedPort, int expectedBaud)
        {
            Assert.That(SerialModem.TryParseSpec(spec, out string port, out int baud), Is.True);
            Assert.That(port, Is.EqualTo(expectedPort));
            Assert.That(baud, Is.EqualTo(expectedBaud));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        [TestCase("COM10:")]
        [TestCase("COM10:fast")]
        [TestCase("COM10:0")]
        [TestCase("COM10:-9600")]
        [TestCase(":115200")]
        public void TryParseSpec_Rejects(string? spec)
        {
            Assert.That(SerialModem.TryParseSpec(spec, out _, out _), Is.False);
        }

        // ---------- config parsing: legacy proxy string SERIAL;port;baud ----------

        [TestCase("SERIAL;COM10;115200", "COM10", 115200)]
        [TestCase("serial;COM10;307200", "COM10", 307200)]
        [TestCase("SERIAL;COM10", "COM10", 115200)]
        [TestCase("SERIAL;COM10;", "COM10", 115200)]
        [TestCase("SERIAL;/dev/ttyACM0;115200", "/dev/ttyACM0", 115200)]
        public void TryParseProxy_Accepts(string proxy, string expectedPort, int expectedBaud)
        {
            Assert.That(SerialModem.TryParseProxy(proxy, out string port, out int baud), Is.True);
            Assert.That(port, Is.EqualTo(expectedPort));
            Assert.That(baud, Is.EqualTo(expectedBaud));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("SERVER;;1360")]
        [TestCase("CLIENT;localhost;1360")]
        [TestCase("SERIAL")]
        [TestCase("SERIAL;;115200")]
        [TestCase("SERIAL;COM10;fast")]
        [TestCase("SERIAL;COM10;0")]
        [TestCase("SERIAL;COM10;115200;extra")]
        public void TryParseProxy_Rejects(string? proxy)
        {
            Assert.That(SerialModem.TryParseProxy(proxy, out _, out _), Is.False);
        }

        // ---------- the modem ----------

        [Test]
        public void Open_RaisesDtrAndRts_AndReportsLineUp()
        {
            FakeSerialLine line = new FakeSerialLine("FAKE1");
            using SerialModem modem = new SerialModem(line, 115200);

            bool connectedEvent = false;
            modem.OnConnected += v => connectedEvent = v;

            Assert.That(modem.Open(), Is.True);
            Assert.That(line.DtrEnable, Is.True, "the gateways read DTR as 'host present'");
            Assert.That(line.RtsEnable, Is.True);
            Assert.That(modem.IsConnected, Is.True);
            Assert.That(connectedEvent, Is.True);
            Assert.That(modem.DataSetReady, Is.True);
            Assert.That(modem.SignalDetector, Is.True);

            modem.Stop();
            Assert.That(line.DtrEnable, Is.False, "DTR drops when the emulator lets go of the port");
            Assert.That(modem.IsConnected, Is.False);
        }

        [Test]
        public void Open_Failure_ReturnsFalse_AndStaysDown()
        {
            FakeSerialLine line = new FakeSerialLine("FAKE1") { FailOpen = true };
            using SerialModem modem = new SerialModem(line, 115200);

            Assert.That(modem.Open(), Is.False);
            Assert.That(modem.IsConnected, Is.False);
            // Sending on a modem that never opened is a no-op, not a crash.
            Assert.DoesNotThrow(() => modem.SendBytes(new byte[] { 0x7E, 0x7E }));
            Assert.That(line.Written.Length, Is.EqualTo(0));
        }

        [Test]
        public void SendBytes_PassesEveryByteValueUnchanged()
        {
            FakeSerialLine line = new FakeSerialLine("FAKE1");
            using SerialModem modem = new SerialModem(line);
            Assert.That(modem.Open(), Is.True);

            // All 256 byte values, including the flag 0x7E, the escape 0x7D, 0x00 and 0x11/0x13
            // (XON/XOFF) - nothing may be added, removed or changed on the way out.
            byte[] all = new byte[256];
            for (int i = 0; i < all.Length; i++) all[i] = (byte)i;

            modem.SendBytes(all);
            modem.SendBytes(new ReadOnlySpan<byte>(all, 10, 5));
            modem.SendByte(0x7E);

            byte[] written = line.Written;
            Assert.That(written.Length, Is.EqualTo(256 + 5 + 1));
            for (int i = 0; i < 256; i++) Assert.That(written[i], Is.EqualTo((byte)i), $"byte {i}");
            for (int i = 0; i < 5; i++) Assert.That(written[256 + i], Is.EqualTo((byte)(10 + i)));
            Assert.That(written[261], Is.EqualTo((byte)0x7E));
        }

        [Test]
        public void ReceivedBytes_ArriveUnchanged_OnReceivedData()
        {
            FakeSerialLine line = new FakeSerialLine("FAKE1");
            using SerialModem modem = new SerialModem(line);

            byte[] got = new byte[512];
            int gotCount = 0;
            object gate = new object();
            modem.OnReceivedData += (data, length) =>
            {
                lock (gate)
                {
                    Array.Copy(data, 0, got, gotCount, length);
                    gotCount += length;
                }
            };
            Assert.That(modem.Open(), Is.True);

            byte[] all = new byte[256];
            for (int i = 0; i < all.Length; i++) all[i] = (byte)(255 - i);
            line.Inject(all, 0, all.Length);

            WaitFor(() => { lock (gate) { return gotCount >= 256; } }, 2000);
            lock (gate)
            {
                Assert.That(gotCount, Is.EqualTo(256));
                for (int i = 0; i < 256; i++) Assert.That(got[i], Is.EqualTo((byte)(255 - i)), $"byte {i}");
            }
        }

        [Test]
        public void Unplug_IsReported_AndDoesNotThrow()
        {
            FakeSerialLine line = new FakeSerialLine("FAKE1");
            using SerialModem modem = new SerialModem(line);
            Assert.That(modem.Open(), Is.True);

            string? lostReason = null;
            bool? connected = null;
            modem.OnPortLost += r => lostReason = r;
            modem.OnConnected += v => connected = v;

            line.Unplug();

            // OnPortLost is the last thing the report does, so wait for it, not for PortLost.
            WaitFor(() => Volatile.Read(ref lostReason) != null, 2000);
            Assert.That(modem.PortLost, Is.True);
            Assert.That(lostReason, Is.Not.Null);
            Assert.That(connected, Is.False);
            Assert.That(modem.IsConnected, Is.False);
            Assert.That(modem.SignalDetector, Is.False, "carrier drops when the port vanishes");

            // The emulator keeps sending frames; they are thrown away, nothing throws.
            Assert.DoesNotThrow(() => modem.SendBytes(new byte[] { 1, 2, 3 }));
            Assert.DoesNotThrow(() => modem.Stop());
        }

        [Test]
        public void Write_Failure_ReportsLostPort()
        {
            FakeSerialLine line = new FakeSerialLine("FAKE1");
            using SerialModem modem = new SerialModem(line);
            Assert.That(modem.Open(), Is.True);

            int lostCount = 0;
            modem.OnPortLost += _ => Interlocked.Increment(ref lostCount);

            line.Unplug();
            Assert.DoesNotThrow(() => modem.SendBytes(new byte[] { 0x7E }));
            WaitFor(() => Volatile.Read(ref lostCount) >= 1, 2000);
            // Give the reader thread time to see the failure too; it must not report it again.
            Thread.Sleep(300);

            Assert.That(modem.PortLost, Is.True);
            Assert.That(Volatile.Read(ref lostCount), Is.EqualTo(1), "reported once, by whichever side saw it first");
        }

        [Test]
        public void GuestDtrAndRts_DoNotMoveThePortPins()
        {
            FakeSerialLine line = new FakeSerialLine("FAKE1");
            using SerialModem modem = new SerialModem(line);
            Assert.That(modem.Open(), Is.True);

            bool? dtrEvent = null;
            bool? rtsEvent = null;
            modem.OnDataTerminalReady += v => dtrEvent = v;
            modem.OnRequestToSend += v => rtsEvent = v;

            modem.SetDTR(true);
            modem.SetDTR(false);
            modem.SetRTS(true);
            modem.SetRTS(false);

            Assert.That(dtrEvent, Is.False);
            Assert.That(rtsEvent, Is.False);
            Assert.That(line.DtrEnable, Is.True, "host-present DTR stays up while the port is held");
            Assert.That(line.RtsEnable, Is.True);
        }

        // ---------- wired into the ConnectionManager and the HDLC controller ----------

        [Test]
        public void ConnectionManager_RegisterStreamSerial_AttachesAndRaisesReadyForSending()
        {
            FakeSerialLine line = new FakeSerialLine("FAKE7");
            SerialModem modem = new SerialModem(line, 307200);
            NDBusHDLC hdlc = new NDBusHDLC(1, "", enableDMA: true);
            ConnectionManager cm = new ConnectionManager();
            try
            {
                Assert.That(cm.RegisterStreamSerial(hdlc, modem), Is.True);
                Assert.That(hdlc.Modem, Is.SameAs(modem));
                Assert.That(cm.StreamDeviceCount, Is.EqualTo(1));

                // The controller turns "connected" into CTS; that only works if it was listening
                // before the port came up.
                Assert.That(modem.ClearToSend, Is.True);

                DeviceConnectionInfo[] all = cm.GetAllConnections();
                DeviceConnectionInfo info = all[all.Length - 1];
                Assert.That(info.ConnectionType, Is.EqualTo(ConnectionType.Serial));
                Assert.That(info.IsConnected, Is.True);
                Assert.That(info.RemoteEndpoint, Is.EqualTo("FAKE7:307200"));
            }
            finally
            {
                modem.Dispose();
            }
        }

        [Test]
        public void ConnectionManager_RegisterStreamSerial_OpenFailure_ReturnsFalse()
        {
            FakeSerialLine line = new FakeSerialLine("FAKE8") { FailOpen = true };
            SerialModem modem = new SerialModem(line);
            NDBusHDLC hdlc = new NDBusHDLC(1, "", enableDMA: true);
            ConnectionManager cm = new ConnectionManager();

            Assert.That(cm.RegisterStreamSerial(hdlc, modem), Is.False);
            Assert.That(cm.StreamDeviceCount, Is.EqualTo(0));
            Assert.That(hdlc.Modem, Is.Not.SameAs(modem), "a port that did not open is not left attached");
        }

        private static void WaitFor(Func<bool> condition, int timeoutMs)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (!condition() && DateTime.UtcNow < end)
            {
                Thread.Sleep(5);
            }
        }
    }
}
