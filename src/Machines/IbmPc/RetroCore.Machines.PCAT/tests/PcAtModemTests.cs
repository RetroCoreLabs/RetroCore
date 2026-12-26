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
using RetroCore.Abstractions.Scheduling;
using NUnit.Framework;
using RetroCore.Devices.Isa;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// A Hayes Smartmodem 2400 on a PC/AT serial port (<c>--ttyN=modem</c>), driven the way a guest
    /// drives it: through the NS16450's registers at COM1 (0x3F8).
    /// </summary>
    /// <remarks>
    /// <para>Registers (NS16450 data sheet): 0x3F8 THR/RBR, 0x3FB LCR (bit 7 DLAB), 0x3FC MCR
    /// (bit 0 DTR, bit 1 RTS, bit 3 OUT 2), 0x3FD LSR (bit 0 data ready, bit 5 THR empty), 0x3FE
    /// MSR (bit 4 CTS, bit 5 DSR, bit 6 RI, bit 7 DCD). The modem's behaviour is from the Hayes
    /// V-series Smartmodem 2400 User's Guide (1987); its own tests are in Machines.Base
    /// (HayesSmartmodem2400Tests).</para>
    /// <para>The call tests use real TCP connections on this computer's loopback address, so they
    /// wait on the host as well as on the emulated line.</para>
    /// </remarks>
    [TestFixture]
    public class PcAtModemTests
    {
        private const ushort Com1 = 0x3F8;

        // 2400 bit/s: 1.8432 MHz / (16 x 48).
        private const int Divisor2400 = 48;

        /// <summary>
        /// The guest types AT and a carriage return to the modem and reads back the echo and OK.
        /// </summary>
        [Test]
        public void Guest_TypesAt_ReadsOk()
        {
            using PcAt386Machine machine = NewMachine("--tty0=modem");
            Guest guest = new Guest(machine);

            guest.Type("AT\r");
            string answer = guest.ReadFor(0.1);

            Assert.That(answer, Is.EqualTo("AT\r\r\nOK\r\n"));
        }

        /// <summary>
        /// The modem's lines reach the chip's MSR: CTS follows the guest's RTS, DSR and DCD are on
        /// (all three the factory settings, guide 5-12 to 5-15), and once the carrier option is set
        /// to follow the carrier, DCD is off with no call.
        /// </summary>
        [Test]
        public void ModemLines_ReachTheMsr()
        {
            using PcAt386Machine machine = NewMachine("--tty0=modem");
            Guest guest = new Guest(machine);

            Assert.That(guest.Msr & 0xB0, Is.EqualTo(0xB0), "CTS (RTS is on), DSR, DCD");
            machine.Bus.WriteIO(Com1 + 4, 0x09);    // DTR and OUT 2, RTS off
            guest.Clock(10);
            Assert.That(guest.Msr & 0x10, Is.Zero, "CTS follows RTS");

            machine.Bus.WriteIO(Com1 + 4, 0x0B);
            guest.Type("AT&C1\r");
            guest.ReadFor(0.1);
            Assert.That(guest.Msr & 0x80, Is.Zero, "DCD off: no carrier");
        }

        /// <summary>
        /// One PC calls another: the second rings (RI and RING), answers with ATA, both report
        /// CONNECT 2400 and carry data both ways; DCD is on at both while the call lasts. Then the
        /// caller drops DTR under the hang-up option (the guide's ampersand-D2) and the other end
        /// reports NO CARRIER once S10 (1.4 s) has passed without the carrier.
        /// </summary>
        [Test]
        public void TwoPcs_CallEachOther_AndDtrHangsUp()
        {
            int port = FreePort();
            using PcAt386Machine caller = NewMachine("--tty0=modem");
            using PcAt386Machine callee = NewMachine("--tty0=modem:" + port);
            Guest a = new Guest(caller);
            Guest b = new Guest(callee);

            a.Type("ATE0&C1&D2\r");
            b.Type("ATE0&C1\r");
            Assert.That(a.ReadFor(0.1), Does.EndWith("\r\nOK\r\n"));
            Assert.That(b.ReadFor(0.1), Does.EndWith("\r\nOK\r\n"));

            a.Type("ATDT" + port + "\r");
            string ring = RunBoth(a, b, () => b.Text.Contains("RING\r\n"), 10);
            Assert.That(ring, Does.Contain("RING"), "the called PC rings");
            Assert.That(b.Msr & 0x40, Is.Not.Zero, "RI is on while it rings");

            // Commands are not taken while the phone rings (guide 1-5): wait for the ring to end.
            RunBoth(a, b, () => (b.Msr & 0x40) == 0, 10);
            b.Type("ATA\r");
            RunBoth(a, b, () => a.Text.Contains("CONNECT 2400\r\n") && b.Text.Contains("CONNECT 2400\r\n"), 10);
            Assert.That(a.Text, Does.Contain("\r\nCONNECT 2400\r\n"));
            Assert.That(b.Text, Does.Contain("\r\nCONNECT 2400\r\n"));
            Assert.That(a.Msr & 0x80, Is.Not.Zero, "DCD on at the caller");
            Assert.That(b.Msr & 0x80, Is.Not.Zero, "DCD on at the answerer");

            a.Clear();
            b.Clear();
            a.Type("hello");
            RunBoth(a, b, () => b.Text.Contains("hello"), 10);
            b.Type("world");
            RunBoth(a, b, () => a.Text.Contains("world"), 10);
            Assert.That(b.Text, Is.EqualTo("hello"));
            Assert.That(a.Text, Is.EqualTo("world"));

            caller.Bus.WriteIO(Com1 + 4, 0x0A);    // DTR off
            RunBoth(a, b, () => b.Text.Contains("NO CARRIER\r\n"), 10);
            Assert.That(b.Text, Does.EndWith("\r\nNO CARRIER\r\n"));
            Assert.That(b.Msr & 0x80, Is.Zero, "DCD off at the answerer");
        }

        /// <summary>
        /// Releasing the machine closes its modem's TCP port, so a new machine can take calls on
        /// the same port. Before this, the host never released a machine and the port stayed taken.
        /// </summary>
        [Test]
        public void Dispose_FreesTheModemPort()
        {
            int port = FreePort();
            PcAt386Machine first = NewMachine("--tty0=modem:" + port);
            first.Dispose();

            using PcAt386Machine second = NewMachine("--tty0=modem:" + port);
            Assert.That(second.SerialLine(0).Modem, Is.Not.Null);
        }

        /// <summary>
        /// A port already taken is refused with the port named, not ignored.
        /// </summary>
        [Test]
        public void ModemPort_InUse_IsRefused()
        {
            TcpListener taken = new TcpListener(IPAddress.Any, 0);
            taken.Start();
            try
            {
                int port = ((IPEndPoint)taken.LocalEndpoint).Port;
                PcAt386Machine machine = new PcAt386Machine();
                ArgumentException? ex = Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--tty0=modem:" + port }));
                Assert.That(ex!.Message, Does.Contain(port.ToString()));
                machine.Dispose();
            }
            finally
            {
                taken.Stop();
            }
        }

        // ---- Helpers ----------------------------------------------------------------------

        private static PcAt386Machine NewMachine(string arg)
        {
            PcAt386Machine machine = new PcAt386Machine();
            machine.ConfigureFromArgs(new[] { arg });
            return machine;
        }

        private static int FreePort()
        {
            TcpListener probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        private delegate bool Condition();

        // Clocks both PCs' COM1 lines together until the condition holds or the host deadline
        // passes; the TCP sockets move on the host's own threads meanwhile. Returns b's text.
        private static string RunBoth(Guest a, Guest b, Condition done, int seconds)
        {
            Stopwatch watch = Stopwatch.StartNew();
            while (!done() && watch.Elapsed.TotalSeconds < seconds)
            {
                a.Clock(1152);    // 10 ms of line time each
                b.Clock(1152);
            }
            return b.Text;
        }

        // The guest end of COM1: programs the UART for 2400 bit/s 8N1 with DTR, RTS and OUT 2 on,
        // types into THR when it is empty, and collects what arrives in RBR.
        private sealed class Guest
        {
            private readonly PcAtMachineBase _machine;
            private readonly PcSerialLine _line;
            private readonly StringBuilder _received = new StringBuilder();

            public Guest(PcAtMachineBase machine)
            {
                _machine = machine;
                _line = machine.SerialLine(0);
                machine.Bus.WriteIO(Com1 + 3, 0x80);
                machine.Bus.WriteIO(Com1, Divisor2400);
                machine.Bus.WriteIO(Com1 + 1, 0);
                machine.Bus.WriteIO(Com1 + 3, 0x03);
                machine.Bus.WriteIO(Com1 + 4, 0x0B);
                Clock(10);
            }

            public string Text => _received.ToString();

            public int Msr => _machine.Bus.ReadIO((ushort)(Com1 + 6));

            public void Clear()
            {
                _received.Clear();
            }

            public void Type(string text)
            {
                for (int i = 0; i < text.Length; i++)
                {
                    int guard = 0;
                    while ((_machine.Bus.ReadIO((ushort)(Com1 + 5)) & 0x20) == 0 && guard++ < 100_000)
                    {
                        Clock(1);
                    }
                    _machine.Bus.WriteIO(Com1, (byte)text[i]);
                }
                // Let the last character leave the shifter: 10 bits at divisor 48.
                Clock(48 * 10 * 2);
            }

            public string ReadFor(double seconds)
            {
                Clock((int)(seconds * PcSerialLine.BitClockHz));
                string text = _received.ToString();
                _received.Clear();
                return text;
            }

            public void Clock(int times)
            {
                SchedulerTick tick = default;
                for (int i = 0; i < times; i++)
                {
                    _line.Clock(in tick);
                    if ((_machine.Bus.ReadIO((ushort)(Com1 + 5)) & 0x01) != 0)
                    {
                        _received.Append((char)_machine.Bus.ReadIO(Com1));
                    }
                }
            }
        }
    }
}
