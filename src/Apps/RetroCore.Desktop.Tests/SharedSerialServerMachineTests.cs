//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Machines.PCAT;
using RetroCore.Transports.Tcp;
using NUnit.Framework;
using RetroCore.Devices.Isa;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// A PC/AT's COM1 set to <c>shared</c> (<c>--tty0=shared</c>) and reached through the
    /// machine's shared serial server, telnet side: picking the port gives the guest carrier,
    /// bytes the client types reach the guest's UART and what the guest sends back reaches the
    /// client, and leaving the port with the menu key drops the carrier again.
    /// </summary>
    /// <remarks>
    /// <para>The test plays the guest through the NS16450's registers at COM1 (0x3F8), as the
    /// PC/AT serial tests do: it programs 9600 bit/s 8N1 with DTR, RTS and OUT 2 on, and echoes
    /// every byte that arrives in RBR back through THR. MSR (0x3FE) bit 7 is DCD (NS16450 data
    /// sheet).</para>
    /// <para>It plays the host's run loop too: <c>DrainConsoleInput</c> is where the server's
    /// attach and detach are carried out on the machine thread. Lives here because this project
    /// already references both the PC/AT and the host transports.</para>
    /// </remarks>
    [TestFixture]
    public class SharedSerialServerMachineTests
    {
        private const ushort Com1 = 0x3F8;
        private const int WaitMs = 5000;

        /// <summary>
        /// The guest's COM1, picked through the shared server, echoes what the client types; the
        /// carrier follows the client.
        /// </summary>
        [Test]
        public void SharedCom1_PickedThroughTheServer_EchoesBytes_AndCarrierFollowsTheClient()
        {
            using PcAt286Machine machine = new PcAt286Machine();
            machine.ConfigureFromArgs(new[] { "--tty0=shared" });
            // What a host does on attach: publishes the serial ports as character devices.
            machine.InitializeActivity();
            Guest guest = new Guest(machine);
            Assert.That(guest.Msr & 0x80, Is.Zero, "no client yet: no carrier");

            TelnetPortSelectorServer server = new TelnetPortSelectorServer(machine.CharacterDevices, 0);
            Assert.That(server.Start(), Is.True);
            try
            {
                using TcpClient client = new TcpClient("127.0.0.1", server.Port);
                client.ReceiveTimeout = 20;
                StringBuilder seen = new StringBuilder();
                Assert.That(RunUntil(machine, guest, client, seen, () => seen.ToString().Contains("> ")), Is.True, "the menu: " + seen);
                // Since 2026-11-18 the list also says which ISA slot the port's card is in; the
                // PC/AT's default card set has the COM1 card in slot 1 (PcAtDefaultCards).
                Assert.That(seen.ToString(), Does.Contain("1) COM1 (tty0, ISA slot 1)"), "listed by the name the guest uses and its card's slot");
                Assert.That(seen.ToString(), Does.Not.Contain("tty1"), "COM2 is a terminal, not shared");

                Send(client, "1\r");
                Assert.That(RunUntil(machine, guest, client, seen, () => (guest.Msr & 0x80) != 0), Is.True, "picking the port gives the guest carrier");

                seen.Clear();
                Send(client, "ECHO");
                Assert.That(RunUntil(machine, guest, client, seen, () => seen.ToString().Contains("ECHO")), Is.True, "the guest echoed what the client typed: '" + seen + "'");
                Assert.That(guest.Received, Does.Contain("ECHO"), "the bytes went through the UART");

                client.GetStream().Write(new byte[] { 0x1E, (byte)'m' }, 0, 2);
                Assert.That(RunUntil(machine, guest, client, seen, () => (guest.Msr & 0x80) == 0 && seen.ToString().Contains("Left")), Is.True,
                    "leaving the port drops the carrier and shows the menu again: '" + seen + "'");
                Assert.That(machine.CharacterDevices.IsBusy("tty0"), Is.False, "the port is free again");
            }
            finally
            {
                server.Stop();
            }
        }

        private delegate bool Condition();

        // Plays the host loop (DrainConsoleInput) and the guest (clock the line, echo) while
        // collecting what the client receives, until the condition holds or the wait ends.
        private static bool RunUntil(PcAt286Machine machine, Guest guest, TcpClient client, StringBuilder seen, Condition done)
        {
            byte[] buf = new byte[256];
            Stopwatch watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < WaitMs)
            {
                machine.DrainConsoleInput();
                guest.Clock(1152);   // about 10 ms of line time
                if (client.Available > 0)
                {
                    int n = client.GetStream().Read(buf, 0, buf.Length);
                    seen.Append(Encoding.ASCII.GetString(buf, 0, n));
                }
                if (done()) return true;
            }
            return done();
        }

        private static void Send(TcpClient client, string text)
        {
            byte[] b = Encoding.ASCII.GetBytes(text);
            client.GetStream().Write(b, 0, b.Length);
        }

        // The guest end of COM1: 9600 bit/s 8N1, DTR + RTS + OUT 2, echoes every byte received.
        private sealed class Guest
        {
            private readonly PcAt286Machine _machine;
            private readonly PcSerialLine _line;
            private readonly StringBuilder _received = new StringBuilder();

            public Guest(PcAt286Machine machine)
            {
                _machine = machine;
                _line = machine.SerialLine(0);
                machine.Bus.WriteIO(Com1 + 3, 0x80);   // DLAB
                machine.Bus.WriteIO(Com1, 12);         // 115200 / 12 = 9600 bit/s
                machine.Bus.WriteIO(Com1 + 1, 0);
                machine.Bus.WriteIO(Com1 + 3, 0x03);   // 8N1
                machine.Bus.WriteIO(Com1 + 4, 0x0B);   // DTR, RTS, OUT 2
                Clock(10);
            }

            public string Received => _received.ToString();

            public int Msr => _machine.Bus.ReadIO((ushort)(Com1 + 6));

            public void Clock(int times)
            {
                SchedulerTick tick = default;
                for (int i = 0; i < times; i++)
                {
                    _line.Clock(in tick);
                    if ((_machine.Bus.ReadIO((ushort)(Com1 + 5)) & 0x01) != 0)
                    {
                        byte b = (byte)_machine.Bus.ReadIO(Com1);
                        _received.Append((char)b);
                        // Echo: wait for THR empty (LSR bit 5), then send it back.
                        int guard = 0;
                        while ((_machine.Bus.ReadIO((ushort)(Com1 + 5)) & 0x20) == 0 && guard++ < 100_000)
                        {
                            _line.Clock(in tick);
                        }
                        _machine.Bus.WriteIO(Com1, b);
                    }
                }
            }
        }
    }
}
