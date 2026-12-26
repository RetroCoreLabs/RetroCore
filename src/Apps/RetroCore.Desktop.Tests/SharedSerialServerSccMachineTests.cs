//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Chips.Zilog.SCC.Z8530;
using RetroCore.Machines.Base;
using RetroCore.Machines.MacClassic;
using RetroCore.Machines.Sun3;
using RetroCore.Transports.Tcp;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The <c>shared</c> choice on the Zilog 8530 serial ports, one machine of each family: a Sun-3
    /// ttyb (<c>--ttyb=shared</c>) and a Macintosh Plus printer port (<c>--printer-port=shared</c>).
    /// The machine's shared serial server (telnet side) lists only that port, a client picks it,
    /// what the guest's SCC sends reaches the client, what the client types reaches the SCC's
    /// receiver, and setting the port back to terminal takes it off the list.
    /// </summary>
    /// <remarks>
    /// <para>The test plays the guest at the SCC's channel B registers, as the Sun-3 ttyb and Mac
    /// printer-port tests do: WR5 = 0x68 selects 8 data bits with the transmitter on, a byte
    /// written to the data register goes out, and RR0 bit 0 says a received byte is waiting in the
    /// data register (Zilog ESCC Technical Manual, 1991). No guest program runs.</para>
    /// <para>It plays the host's run loop too: <c>DrainConsoleInput</c> carries out the server's
    /// attach and detach on the machine thread and moves typed bytes into the SCC.</para>
    /// <para>Whether the modem inputs follow the client is checked per machine family
    /// (Sun3SharedTtybCarrierTests, Sun4mSharedTtybCarrierTests, MacSharedPortCarrierTests), so
    /// nothing here checks DCD or CTS.</para>
    /// </remarks>
    [TestFixture]
    public class SharedSerialServerSccMachineTests
    {
        private const int WaitMs = 5000;

        // Sun-3 ttyb: channel B of the console SCC (Sun3TtybPrinterTests).
        private const uint SunTtybControl = 0x0002_0000u;
        private const uint SunTtybData = 0x0002_0002u;

        // Macintosh printer port: SCC channel B (MacSerialPrinterPortTests).
        private const uint MacChBControl = 0;
        private const uint MacChBData = 4;

        private delegate bool Condition();

        [Test]
        public void Sun3_TtybSetToShared_IsPickedThroughTheServer_AndBytesFlowBothWays()
        {
            Sun3Machine machine = new Sun3Machine("60", new byte[0x10000]);
            machine.ConfigureFromArgs(new[] { "--ttyb=shared" });
            machine.InitializeActivity();
            Assert.That(machine.CharacterDevices.IsShared("ttyb"), Is.True);
            Assert.That(machine.CharacterDevices.IsShared("ttya"), Is.False);
            RunBothWays(machine, machine.SccConsole, SunTtybControl, SunTtybData, "ttyb", "ttya");

            machine.ConfigureFromArgs(new[] { "--ttyb=terminal" });
            Assert.That(machine.CharacterDevices.IsShared("ttyb"), Is.False, "back to terminal: no longer offered");
        }

        [Test]
        public void MacPlus_PrinterPortSetToShared_IsPickedThroughTheServer_AndBytesFlowBothWays()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.EmulatedChip);
            machine.ConfigureFromArgs(new[] { "--printer-port=shared" });
            machine.InitializeActivity();
            Assert.That(machine.CharacterDevices.IsShared("printer-port"), Is.True);
            Assert.That(machine.PrinterPorts, Is.Empty, "shared is not a printer");
            RunBothWays(machine, machine.SCC, MacChBControl, MacChBData, "printer-port", "modem-port");

            machine.ConfigureFromArgs(new[] { "--printer-port=printer" });
            Assert.That(machine.CharacterDevices.IsShared("printer-port"), Is.False, "a printer now: no longer offered");
            Assert.That(machine.PrinterPorts.Count, Is.EqualTo(1));
        }

        // The client sees only the shared port, picks it, gets what the SCC sends and its typing
        // reaches the SCC's receiver.
        private static void RunBothWays(MachineBase machine, Z8530SCC scc, uint control, uint data, string shared, string notShared)
        {
            TelnetPortSelectorServer server = new TelnetPortSelectorServer(machine.CharacterDevices, 0);
            Assert.That(server.Start(), Is.True);
            try
            {
                using TcpClient client = new TcpClient("127.0.0.1", server.Port);
                client.ReceiveTimeout = 20;
                StringBuilder seen = new StringBuilder();
                Assert.That(RunUntil(machine, client, seen, () => seen.ToString().Contains("> ")), Is.True, "the menu: " + seen);
                Assert.That(seen.ToString(), Does.Contain("1) " + shared), "the shared port is listed");
                Assert.That(seen.ToString(), Does.Not.Contain(notShared), "the other port is not shared");

                Send(client, "1\r");
                Assert.That(RunUntil(machine, client, seen, () => machine.CharacterDevices.IsBusy(shared)), Is.True, "picking the port attaches it");
                // IsBusy is also true while the attach is only asked for (CharacterDeviceManager,
                // 2026-11-18), and a byte the SCC sends before the attach is carried out reaches no
                // one, as on a real port with nothing plugged in. The request is queued by now, so
                // one more pass of the host loop on this (the machine's) thread carries it out.
                // Without this the test lost "OK" about once per full UI run (2026-11-22).
                machine.DrainConsoleInput();

                seen.Clear();
                scc.WriteByte(control, 5);
                scc.WriteByte(control, 0x68);
                scc.WriteByte(data, (byte)'O');
                scc.WriteByte(data, (byte)'K');
                Assert.That(RunUntil(machine, client, seen, () => seen.ToString().Contains("OK")), Is.True, "what the SCC sends reaches the client: '" + seen + "'");

                Send(client, "Z");
                Assert.That(RunUntil(machine, client, seen, () => (scc.ReadByte(control) & 0x01) != 0), Is.True, "the typed byte reaches the SCC's receiver");
                Assert.That(scc.ReadByte(data), Is.EqualTo((byte)'Z'));

                client.Close();
                Assert.That(RunUntil(machine, null, seen, () => !machine.CharacterDevices.IsBusy(shared)), Is.True, "leaving frees the port");
            }
            finally
            {
                server.Stop();
            }
        }

        // Plays the host loop (DrainConsoleInput) while collecting what the client receives, until
        // the condition holds or the wait ends.
        private static bool RunUntil(MachineBase machine, TcpClient? client, StringBuilder seen, Condition done)
        {
            byte[] buf = new byte[256];
            Stopwatch watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < WaitMs)
            {
                machine.DrainConsoleInput();
                if (client != null && client.Available > 0)
                {
                    int n = client.GetStream().Read(buf, 0, buf.Length);
                    seen.Append(Encoding.ASCII.GetString(buf, 0, n));
                }
                if (done()) return true;
                System.Threading.Thread.Sleep(2);
            }
            return done();
        }

        private static void Send(TcpClient client, string text)
        {
            byte[] b = Encoding.ASCII.GetBytes(text);
            client.GetStream().Write(b, 0, b.Length);
        }
    }
}
