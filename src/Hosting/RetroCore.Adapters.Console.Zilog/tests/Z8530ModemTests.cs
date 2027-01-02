//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Chips.Zilog.SCC.Z8530;
using RetroCore.Machines.Base.Console;
using NUnit.Framework;

namespace RetroCore.Adapters.Console.Zilog.Tests
{
    /// <summary>
    /// The shared Hayes modem on an SCC serial port (the port setting <c>modem</c>,
    /// <see cref="Z8530PrinterPorts"/> with a <see cref="Z8530ModemCable"/>): the guest programs
    /// the channel as a serial driver does, dials a number listed in the machine's phone book, and
    /// the call reaches a listener on 127.0.0.1; bytes go both ways, and the modem's carrier is
    /// seen by the chip on the inputs the cable connects (RR0 bit 5 CTS, bit 3 DCD).
    /// </summary>
    /// <remarks>
    /// The test SCC has the default pins: address bit 0 picks channel A, bit 1 the data port, so
    /// channel B control is address 0 and its data address 2. The clock is the test's own,
    /// standing in for the machine's emulated time.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class Z8530ModemTests
    {
        private const uint ChBControl = 0;

        // WR0 command 2.
        private const byte ResetExternalStatusInterrupts = 0x10;
        private const uint ChBData = 2;
        private const double Pclk = 4_915_200.0;

        private TcpListener _listener = null!;
        private Z8530SCC _scc = null!;
        private Z8530ChannelConsole _ttyb = null!;
        private Z8530PrinterPorts _ports = null!;
        private long _nanoseconds;

        [SetUp]
        public void SetUp()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            int port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _scc = new Z8530SCC();
            _ttyb = new Z8530ChannelConsole(_scc, channelA: false, "ttyb");
            CharacterDeviceManager devices = new CharacterDeviceManager();
            Assert.That(devices.ModemPhoneBook.TryAdd("5551234", "127.0.0.1", port, out string error), Is.True, error);
            _nanoseconds = 1;
            _ports = new Z8530PrinterPorts(devices, Z8530PrinterHandshake.Cts,
                new Z8530ModemCable(Z8530ModemSignal.CarrierDetect, Z8530ModemSignal.CarrierDetect, Pclk, 0, () => _nanoseconds), _ttyb);
        }

        [TearDown]
        public void TearDown()
        {
            _ports.ClosePhoneLines();
            _listener.Stop();
            _listener.Dispose();
        }

        /// <summary>
        /// The bit rate the modem sees is the one the guest set: 2400 bit/s from PCLK 4.9152 MHz,
        /// x16, time constant 62; 9600 with time constant 14.
        /// </summary>
        [Test]
        public void TheBitRate_IsWorkedOutFromTheRegisters()
        {
            Z8530ModemCable cable = new Z8530ModemCable(Z8530ModemSignal.CarrierDetect, Z8530ModemSignal.None, Pclk, 0, () => 0);
            Assert.That(cable.TransmitBitRate(false, 0x44, 0x50, 62, 0, 0x03), Is.EqualTo(2400));
            Assert.That(cable.TransmitBitRate(false, 0x44, 0x50, 14, 0, 0x03), Is.EqualTo(9600));
            Assert.Throws<NotSupportedException>(() => cable.TransmitBitRate(false, 0x44, 0x50, 62, 0, 0x01), "a generator on RTxC with no RTxC frequency");
            Assert.Throws<NotSupportedException>(() => cable.TransmitBitRate(false, 0x44, 0x08, 62, 0, 0x03), "a transmit clock on TRxC");
        }

        /// <summary>
        /// Each channel's generator on RTxC uses that channel's own RTxC clock: on the Macintosh
        /// IIci RTxCA is 3.672 MHz and RTxCB 7.38336 MHz (Guide to the Macintosh Family Hardware,
        /// 2nd edition, Figure 10-5, page 369). x16, time constant 46 on A: 3 672 000 / (2 x 16 x 48)
        /// = 2390.6; 94 on B: 7 383 360 / (2 x 16 x 96) = 2403.4.
        /// </summary>
        [Test]
        public void TheBitRate_UsesEachChannelsOwnRtxc()
        {
            Z8530ModemCable cable = new Z8530ModemCable(Z8530ModemSignal.CarrierDetect, Z8530ModemSignal.None, 7_383_360.0, 3_672_000.0, 7_383_360.0, () => 0);
            Assert.That(cable.TransmitBitRate(true, 0x44, 0x50, 46, 0, 0x01), Is.EqualTo(2391));
            Assert.That(cable.TransmitBitRate(false, 0x44, 0x50, 94, 0, 0x01), Is.EqualTo(2403));
        }

        /// <summary>
        /// Plain "modem" is refused on ports built without a modem cable, and taken on ports with one.
        /// </summary>
        [Test]
        public void TheModemChoice_IsTakenOnlyWithACable()
        {
            Z8530PrinterPorts withoutCable = new Z8530PrinterPorts(new Z8530ChannelConsole(new Z8530SCC(), channelA: false, "ttyb"));
            Assert.Throws<ArgumentException>(() => withoutCable.TryConfigure("--ttyb=modem"));

            Assert.That(_ports.TryConfigure("--ttyb=modem"), Is.True);
            Assert.That(_ttyb.Modem, Is.Not.Null);
            Assert.That(_ports.SettingOf("ttyb"), Is.EqualTo("modem:0"), "plain modem reads as modem with no port for incoming calls");
            _ports.TryConfigure("--ttyb=terminal");
            Assert.That(_ttyb.Modem, Is.Null);
        }

        /// <summary>
        /// ATDT of a listed number connects to the listener; CONNECT comes back through the receive
        /// FIFO; carrier shows on RR0 (CTS and DCD, the cable here); a byte goes each way; the far
        /// end hanging up drops carrier and NO CARRIER comes back.
        /// </summary>
        [Test]
        public void ADialledListedNumber_ConnectsToTheListener_BytesBothWays_CarrierOnTheChip()
        {
            Assert.That(_ports.TryConfigure("--ttyb=modem"), Is.True);
            ProgramChannelFor2400();
            // Factory setting &C0 holds DCD on (Hayes Smartmodem 2400 manual, 5-12): the guest asks
            // for DCD to follow the far end, as a dial-out program does.
            Send("ATE0&C1\r");
            Assert.That(Receive(2000), Does.Contain("OK"));
            Assert.That(ReadRr0() & 0x28, Is.EqualTo(0), "no carrier before a call");
            Send("ATDT555-1234\r");

            Socket? far = null;
            StringBuilder seen = new StringBuilder();
            Stopwatch clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 10_000 && !seen.ToString().Contains("CONNECT"))
            {
                if (far == null && _listener.Pending())
                {
                    far = _listener.AcceptSocket();
                }
                seen.Append(Receive(50));
            }
            Assert.That(far, Is.Not.Null, "the call reached the listener the phone book names");
            Assert.That(seen.ToString(), Does.Contain("CONNECT 2400"));
            Assert.That(ReadRr0() & 0x28, Is.EqualTo(0x28), "carrier on CTS and DCD");

            // Guest to far end.
            _scc.WriteByte(ChBData, (byte)'X');
            byte[] one = new byte[1];
            far!.ReceiveTimeout = 5000;
            Assert.That(far.Receive(one), Is.EqualTo(1));
            Assert.That(one[0], Is.EqualTo((byte)'X'));

            // Far end to guest.
            far.Send(new[] { (byte)'Y' });
            Assert.That(WaitForReceive("Y", 5000), Is.True, "the far end's byte reached the receive FIFO");

            // The far end hangs up: carrier drops on the chip, and the modem says so.
            far.Shutdown(SocketShutdown.Both);
            far.Dispose();
            string after = string.Empty;
            clock.Restart();
            while (clock.ElapsedMilliseconds < 10_000 && !after.Contains("NO CARRIER"))
            {
                after += Receive(50);
            }
            Assert.That(after, Does.Contain("NO CARRIER"));
            Assert.That(ReadRr0() & 0x28, Is.EqualTo(0), "carrier gone from CTS and DCD");
        }

        /// <summary>
        /// "isp" puts the modem to the emulated ISP on the port: any dialled number reaches the
        /// ISP the host registered, CONNECT comes back, and bytes go both ways between the guest
        /// and the ISP. One port at a time has it, and a port with no network refuses it.
        /// </summary>
        [Test]
        public void TheIspChoice_DialsTheEmulatedIsp_OnePortAtATime()
        {
            FakeIsp isp = new FakeIsp();
            DialUpServices.Register(loginPrompt => isp);
            Z8530ChannelConsole ttya = new Z8530ChannelConsole(_scc, channelA: true, "ttya");
            Z8530PrinterPorts ports = new Z8530PrinterPorts(new CharacterDeviceManager(), Z8530PrinterHandshake.Cts,
                new Z8530ModemCable(Z8530ModemSignal.CarrierDetect, Z8530ModemSignal.CarrierDetect, Pclk, 0, () => _nanoseconds)
                {
                    Network = new RetroCore.Machines.Base.Network.EthernetManager(),
                },
                ttya, _ttyb);
            try
            {
                Assert.That(ports.TryConfigure("--ttyb=isp"), Is.True);
                Assert.That(_ttyb.Modem, Is.Not.Null);
                ArgumentException? second = Assert.Throws<ArgumentException>(() => ports.TryConfigure("--ttya=isp-slip"));
                Assert.That(second!.Message, Does.Contain("one port at a time"));
                Assert.That(ttya.Modem, Is.Null);

                ProgramChannelFor2400();
                Send("ATE0\r");
                Assert.That(Receive(2000), Does.Contain("OK"));
                Send("ATDT1\r");
                string seen = string.Empty;
                for (int i = 0; i < 200 && !seen.Contains("CONNECT"); i++)
                {
                    seen += Receive(50);
                }
                Assert.That(seen, Does.Contain("CONNECT 2400"));
                Assert.That(isp.Answered, Is.EqualTo(new[] { "1" }));

                _scc.WriteByte(ChBData, (byte)'X');
                isp.Session!.ToCaller.Enqueue((byte)'Y');
                string back = string.Empty;
                for (int i = 0; i < 100 && !back.Contains("Y"); i++)
                {
                    back += Receive(10);
                }
                Assert.That(isp.Session.FromCaller, Does.Contain((byte)'X'), "the guest's byte reached the ISP");
                Assert.That(back, Does.Contain("Y"), "the ISP's byte reached the receive FIFO");

                // The ISP leaves ttyb, so ttya may have it now.
                Assert.That(ports.TryConfigure("--ttyb=terminal"), Is.True);
                Assert.That(ports.TryConfigure("--ttya=isp-slip"), Is.True);
                Assert.That(ttya.Modem, Is.Not.Null);
            }
            finally
            {
                ports.ClosePhoneLines();
            }

            ArgumentException? noNetwork = Assert.Throws<ArgumentException>(() => _ports.TryConfigure("--ttyb=isp"));
            Assert.That(noNetwork!.Message, Does.Contain("no network"));
        }

        private sealed class FakeIsp : IDialUpService
        {
            public readonly System.Collections.Generic.List<string> Answered = new System.Collections.Generic.List<string>();
            public FakeSession? Session;

            public void Poll()
            {
            }

            public IDialUpSession Answer(string number)
            {
                Answered.Add(number);
                Session = new FakeSession();
                return Session;
            }
        }

        private sealed class FakeSession : IDialUpSession
        {
            public readonly System.Collections.Generic.List<byte> FromCaller = new System.Collections.Generic.List<byte>();
            public readonly System.Collections.Generic.Queue<byte> ToCaller = new System.Collections.Generic.Queue<byte>();

            public bool Ended => false;

            public bool TryTakeFromCaller(byte value)
            {
                FromCaller.Add(value);
                return true;
            }

            public bool TryGiveToCaller(out byte value)
            {
                if (ToCaller.Count == 0)
                {
                    value = 0;
                    return false;
                }
                value = ToCaller.Dequeue();
                return true;
            }

            public void CallerHungUp()
            {
            }
        }

        // The guest's serial driver: async x16, one stop bit, 8 bits, transmitter and receiver on,
        // DTR and RTS on, the baud-rate generator from PCLK at 2400 bit/s
        // (4 915 200 / (2 x 16 x 2400) - 2 = 62).
        private void ProgramChannelFor2400()
        {
            WriteRegister(4, 0x44);
            WriteRegister(11, 0x50);
            WriteRegister(12, 62);
            WriteRegister(13, 0);
            WriteRegister(14, 0x03);
            WriteRegister(3, 0xC1);
            WriteRegister(5, 0xEA);
        }

        private void WriteRegister(byte register, byte value)
        {
            _scc.WriteByte(ChBControl, register);
            _scc.WriteByte(ChBControl, value);
        }

        // RR0 as it is now. After a reset the enables of CTS and DCD in WR15 are on, so the first change holds both bits
        // until the program opens the latches: "To guarantee the current status the processor should issue a Reset
        // External/Status Interrupts command in WR0" (Zilog Z8030/Z8530 SCC Technical Manual, 1986, chapter 4).
        private int ReadRr0()
        {
            _scc.WriteByte(ChBControl, ResetExternalStatusInterrupts);
            return _scc.ReadByte(ChBControl);
        }

        private void Send(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                _nanoseconds += 4_166_667;      // one character at 2400 bit/s
                _scc.WriteByte(ChBData, (byte)text[i]);
            }
        }

        // Moves the machine's time on in steps of 1 ms, delivering the port's input as the machine
        // thread does at each run slice, and reads what reached the receive FIFO.
        private string Receive(int milliseconds)
        {
            StringBuilder text = new StringBuilder();
            for (int ms = 0; ms < milliseconds; ms++)
            {
                _nanoseconds += 1_000_000;
                _ttyb.DeliverQueuedInput();
                while ((ReadRr0() & 0x01) != 0)
                {
                    text.Append((char)_scc.ReadByte(ChBData));
                }
                if (ms % 10 == 0)
                {
                    System.Threading.Thread.Yield();
                }
            }
            return text.ToString();
        }

        private bool WaitForReceive(string text, int realMilliseconds)
        {
            Stopwatch clock = Stopwatch.StartNew();
            StringBuilder seen = new StringBuilder();
            while (clock.ElapsedMilliseconds < realMilliseconds)
            {
                seen.Append(Receive(10));
                if (seen.ToString().Contains(text)) return true;
            }
            return false;
        }
    }
}
