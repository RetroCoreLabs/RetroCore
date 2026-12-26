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
using RetroCore.Machines.Base.Console;
using RetroCore.Transports.Tcp;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The machine's shared serial server, telnet side (design
    /// <c>serial-port-shared-server-design.md</c>), over loopback sockets against the real
    /// character-device manager: the list of shared ports, taking a free port, a busy port
    /// refused, all busy, the menu key, leaving, and who may connect.
    /// </summary>
    /// <remarks>
    /// The server asks for attach and detach from its client threads; the machine thread carries
    /// them out (<see cref="CharacterDeviceManager.ApplyPosted"/>). Here the test thread plays the
    /// machine thread: every wait calls ApplyPosted, as a host's run loop does through
    /// <c>MachineBase.DrainConsoleInput</c>. Every server listens on port 0 (a free port) and is
    /// stopped in the test.
    /// </remarks>
    [TestFixture]
    public class SharedSerialServerTests
    {
        private const int WaitMs = 3000;

        /// <summary>
        /// After connecting the client sees the menu's top line and the machine's SHARED ports only,
        /// by the name the guest uses, each free; a port not set to shared is not listed.
        /// </summary>
        [Test]
        public void Connect_ListsOnlySharedPorts_ByTheirGuestName_AsFree()
        {
            CharacterDeviceManager mgr = NewMachine(out _, out _, out _);
            SharedSerialServerOptions options = new SharedSerialServerOptions { Banner = "Lab PC serial lines" };
            TelnetPortSelectorServer server = new TelnetPortSelectorServer(mgr, 0, options);
            Assert.That(server.Start(), Is.True);
            try
            {
                using TcpClient client = Connect(server);
                string menu = ReadUntil(client, mgr, "> ");

                Assert.That(menu, Does.Contain("Lab PC serial lines"));
                Assert.That(menu, Does.Contain("1) COM1 (tty0)"));
                Assert.That(menu, Does.Contain("2) COM3 (tty2)"));
                Assert.That(menu, Does.Not.Contain("tty1"), "tty1 is not set to shared");
                Assert.That(menu, Does.Contain("free"));
                Assert.That(menu, Does.Contain("Ctrl+^ then M"), "the menu says how to come back to it");
            }
            finally { server.Stop(); }
        }

        /// <summary>
        /// A port that says where it is (its card's slot, <see cref="IConsolePlace"/>) shows it in
        /// the list, after the device name; one without a guest name shows the slot after the
        /// device name alone (added 2026-11-18).
        /// </summary>
        [Test]
        public void ThePortList_ShowsTheCardSlot_WhenThePortSaysWhereItIs()
        {
            MachineConsole com1 = new MachineConsole("tty0", ConsoleKind.Serial) { DisplayName = "COM1", Place = "ISA slot 3" };
            MachineConsole bare = new MachineConsole("ttyb", ConsoleKind.Serial) { Place = "ISA slot 4" };
            MachineConsole plain = new MachineConsole("ttya", ConsoleKind.Serial);
            Assert.That(SharedPortMenu.LabelOf(com1), Is.EqualTo("COM1 (tty0, ISA slot 3)"));
            Assert.That(SharedPortMenu.LabelOf(new HistoryBufferedConsole(com1)), Is.EqualTo("COM1 (tty0, ISA slot 3)"),
                "the buffered port the machine registers passes the slot on");
            Assert.That(SharedPortMenu.LabelOf(bare), Is.EqualTo("ttyb (ISA slot 4)"));
            Assert.That(SharedPortMenu.LabelOf(plain), Is.EqualTo("ttya"));
        }

        /// <summary>
        /// Enter takes the first free port: the port is busy from then on, held by the client's
        /// address, what the client types reaches the port, and what the port sends reaches the
        /// client.
        /// </summary>
        [Test]
        public void Enter_TakesTheFirstFreePort_AndBytesFlowBothWays()
        {
            CharacterDeviceManager mgr = NewMachine(out MachineConsole tty0, out _, out _);
            TelnetPortSelectorServer server = new TelnetPortSelectorServer(mgr, 0);
            Assert.That(server.Start(), Is.True);
            try
            {
                using TcpClient client = Connect(server);
                ReadUntil(client, mgr, "> ");
                Send(client, "\r\n");
                Assert.That(ReadUntil(client, mgr, "Connected to COM1 (tty0)"), Does.Contain("Connected to COM1 (tty0)"));
                Assert.That(SpinUntil(mgr, () => mgr.IsBusy("tty0")), Is.True, "the machine thread attached the client to tty0");
                Assert.That(server.SnapshotPorts()[0].Holder, Is.EqualTo("telnet from 127.0.0.1"));

                Send(client, "AB");
                Assert.That(SpinUntil(mgr, () => tty0.PendingInputCount >= 2), Is.True, "typed bytes reach the port");
                Assert.That(tty0.TryDequeueInput(out byte a) && a == (byte)'A', Is.True);
                Assert.That(tty0.TryDequeueInput(out byte b) && b == (byte)'B', Is.True, "the LF after the menu's Enter did not reach the guest");

                tty0.EmitByteToHost((byte)'x');
                Assert.That(ReadUntil(client, mgr, "x"), Does.EndWith("x"), "what the port sends reaches the client");
            }
            finally { server.Stop(); }
        }

        /// <summary>
        /// A port another client is on is listed as busy with who holds it, and picking it is
        /// refused with a line saying so; the free port can still be taken.
        /// </summary>
        [Test]
        public void BusyPort_IsShownBusyWithItsHolder_AndIsRefused()
        {
            CharacterDeviceManager mgr = NewMachine(out _, out _, out _);
            TelnetPortSelectorServer server = new TelnetPortSelectorServer(mgr, 0);
            Assert.That(server.Start(), Is.True);
            try
            {
                using TcpClient first = Connect(server);
                ReadUntil(first, mgr, "> ");
                Send(first, "1\r");
                Assert.That(SpinUntil(mgr, () => mgr.IsBusy("tty0")), Is.True);

                using TcpClient second = Connect(server);
                string menu = ReadUntil(second, mgr, "> ");
                Assert.That(menu, Does.Contain("COM1 (tty0)"), "a busy port is shown, not hidden");
                Assert.That(menu, Does.Contain("busy - telnet from 127.0.0.1"));

                Send(second, "1\r");
                Assert.That(ReadUntil(second, mgr, "Pick a free port."), Does.Contain("COM1 (tty0) is busy - telnet from 127.0.0.1"));
                Send(second, "2\r");
                Assert.That(ReadUntil(second, mgr, "Connected to COM3 (tty2)"), Does.Contain("Connected to COM3 (tty2)"));
            }
            finally { server.Stop(); }
        }

        /// <summary>
        /// The telnet and the SSH side of one machine share one list of who holds which port, so
        /// a port taken over telnet shows in the SSH side's list as busy with the telnet holder
        /// (and the other way), not as "in use on this computer".
        /// </summary>
        [Test]
        public void TelnetAndSsh_ShareOneList_OfWhoHoldsWhichPort()
        {
            CharacterDeviceManager mgr = NewMachine(out _, out _, out _);
            string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "retrocore-mux-tests-" + System.Guid.NewGuid().ToString("N"));
            SharedSerialServerOptions options = new SharedSerialServerOptions
            {
                SshUser = "lab",
                SshPassword = "secret",
                SshHostKeyFile = System.IO.Path.Combine(folder, "ssh-host-key.pem"),
            };
            SharedPortTable table = new SharedPortTable();
            TelnetPortSelectorServer telnet = new TelnetPortSelectorServer(mgr, 0, options, table);
            SshPortSelectorServer ssh = new SshPortSelectorServer(mgr, 0, options, table);
            Assert.That(telnet.Start(), Is.True);
            Assert.That(ssh.Start(out string? problem), Is.True, problem);
            try
            {
                using TcpClient client = Connect(telnet);
                ReadUntil(client, mgr, "> ");
                Send(client, "1\r");
                Assert.That(SpinUntil(mgr, () => mgr.IsBusy("tty0")), Is.True);

                System.Collections.Generic.List<SharedPortEntry> seenBySsh = ssh.SnapshotPorts();
                Assert.That(seenBySsh[0].Label, Is.EqualTo("COM1 (tty0)"));
                Assert.That(seenBySsh[0].Holder, Is.EqualTo("telnet from 127.0.0.1"), "the SSH side knows who took it over telnet");
                Assert.That(seenBySsh[1].Free, Is.True);
            }
            finally
            {
                telnet.Stop();
                ssh.Stop();
                try { System.IO.Directory.Delete(folder, true); }
                catch (System.IO.IOException) { /* in the temp folder */ }
            }
        }

        /// <summary>
        /// When every shared port is taken, the next client is told so and disconnected.
        /// </summary>
        [Test]
        public void AllBusy_TheClientIsToldAndDisconnected()
        {
            CharacterDeviceManager mgr = NewMachine(out _, out _, out _);
            TelnetPortSelectorServer server = new TelnetPortSelectorServer(mgr, 0);
            Assert.That(server.Start(), Is.True);
            try
            {
                using TcpClient a = Connect(server);
                ReadUntil(a, mgr, "> ");
                Send(a, "1\r");
                using TcpClient b = Connect(server);
                ReadUntil(b, mgr, "> ");
                Send(b, "2\r");
                Assert.That(SpinUntil(mgr, () => mgr.IsBusy("tty0") && mgr.IsBusy("tty2")), Is.True);

                using TcpClient c = Connect(server);
                string said = ReadToEnd(c, mgr);
                Assert.That(said, Does.Contain("All shared serial ports are busy"));
                Assert.That(said, Does.Not.Contain("> "), "no menu to pick from");
            }
            finally { server.Stop(); }
        }

        /// <summary>
        /// The menu key then M brings the menu back without dropping the connection: the port is
        /// left (free, nothing attached any more) and the client can pick again. The menu key
        /// pressed twice reaches the guest once.
        /// </summary>
        [Test]
        public void MenuKey_ReturnsToTheMenu_AndFreesThePort()
        {
            CharacterDeviceManager mgr = NewMachine(out MachineConsole tty0, out _, out _);
            int detached = 0;
            mgr.OnTransportDetached += (device, transport) => detached++;
            TelnetPortSelectorServer server = new TelnetPortSelectorServer(mgr, 0);
            Assert.That(server.Start(), Is.True);
            try
            {
                using TcpClient client = Connect(server);
                ReadUntil(client, mgr, "> ");
                Send(client, "1\r");
                Assert.That(SpinUntil(mgr, () => mgr.IsBusy("tty0")), Is.True);

                client.GetStream().Write(new byte[] { 0x1E, 0x1E }, 0, 2);
                Assert.That(SpinUntil(mgr, () => tty0.PendingInputCount >= 1), Is.True);
                Assert.That(tty0.TryDequeueInput(out byte key) && key == 0x1E, Is.True, "the menu key twice sends it once");

                client.GetStream().Write(new byte[] { 0x1E, (byte)'m' }, 0, 2);
                string back = ReadUntil(client, mgr, "> ");
                Assert.That(back, Does.Contain("Left COM1 (tty0)."));
                Assert.That(back, Does.Contain("1) COM1 (tty0)"));
                Assert.That(SpinUntil(mgr, () => !mgr.IsBusy("tty0")), Is.True, "leaving frees the port");
                Assert.That(detached, Is.EqualTo(1), "the machine saw the client leave (carrier lost on a PC line)");
                Assert.That(server.SnapshotPorts()[0].Free, Is.True);
                Assert.That(tty0.PendingInputCount, Is.EqualTo(0), "neither key of the sequence reached the guest");

                Send(client, "1\r");
                Assert.That(ReadUntil(client, mgr, "Connected to COM1 (tty0)"), Does.Contain("Connected"), "the same connection picks again");
            }
            finally { server.Stop(); }
        }

        /// <summary>
        /// A client that disconnects frees its port, and the machine sees it leave.
        /// </summary>
        [Test]
        public void Disconnect_FreesThePort()
        {
            CharacterDeviceManager mgr = NewMachine(out _, out _, out _);
            TelnetPortSelectorServer server = new TelnetPortSelectorServer(mgr, 0);
            Assert.That(server.Start(), Is.True);
            try
            {
                TcpClient client = Connect(server);
                ReadUntil(client, mgr, "> ");
                Send(client, "1\r");
                Assert.That(SpinUntil(mgr, () => mgr.IsBusy("tty0")), Is.True);

                client.Close();
                Assert.That(SpinUntil(mgr, () => !mgr.IsBusy("tty0")), Is.True, "disconnecting frees the port");
                Assert.That(server.ActiveBindingCount, Is.EqualTo(0));
            }
            finally { server.Stop(); }
        }

        /// <summary>
        /// With no port set to shared there is nothing to offer: the client is told how to share
        /// one and disconnected.
        /// </summary>
        [Test]
        public void NoSharedPort_TheClientIsToldAndDisconnected()
        {
            CharacterDeviceManager mgr = new CharacterDeviceManager();
            mgr.RegisterDevice(new MachineConsole("tty0", ConsoleKind.Serial));
            TelnetPortSelectorServer server = new TelnetPortSelectorServer(mgr, 0);
            Assert.That(server.Start(), Is.True);
            try
            {
                using TcpClient client = Connect(server);
                Assert.That(ReadToEnd(client, mgr), Does.Contain("shares no serial ports"));
            }
            finally { server.Stop(); }
        }

        /// <summary>
        /// Telnet takes this computer and the local network only, unless switched to all
        /// addresses: loopback, the private IPv4 ranges, link-local and IPv6 unique-local are local;
        /// public addresses are not.
        /// </summary>
        [TestCase("127.0.0.1", true)]
        [TestCase("10.1.2.3", true)]
        [TestCase("172.16.0.1", true)]
        [TestCase("172.31.255.255", true)]
        [TestCase("192.168.1.20", true)]
        [TestCase("169.254.10.10", true)]
        [TestCase("::1", true)]
        [TestCase("fe80::1", true)]
        [TestCase("fd12:3456::1", true)]
        [TestCase("::ffff:192.168.1.20", true)]
        [TestCase("172.32.0.1", false)]
        [TestCase("8.8.8.8", false)]
        [TestCase("192.169.1.1", false)]
        [TestCase("2001:db8::1", false)]
        [TestCase("::ffff:8.8.8.8", false)]
        public void LocalNetworkOnly_KnowsLocalAddresses(string address, bool local)
        {
            Assert.That(SharedSerialServerOptions.IsLocalNetwork(IPAddress.Parse(address)), Is.EqualTo(local));
        }

        /// <summary>
        /// Local network only is the default, and a client from this computer is served under it.
        /// </summary>
        [Test]
        public void LocalNetworkOnly_IsTheDefault_AndThisComputerIsServed()
        {
            Assert.That(new SharedSerialServerOptions().LocalNetworkOnly, Is.True);
            CharacterDeviceManager mgr = NewMachine(out _, out _, out _);
            TelnetPortSelectorServer server = new TelnetPortSelectorServer(mgr, 0);
            Assert.That(server.Start(), Is.True);
            try
            {
                using TcpClient client = Connect(server);
                Assert.That(ReadUntil(client, mgr, "> "), Does.Contain("COM1 (tty0)"));
            }
            finally { server.Stop(); }
        }

        /// <summary>
        /// The menu key is a setting written ctrl-X; keys a telnet client or every guest needs are
        /// refused with the reason.
        /// </summary>
        [TestCase("ctrl-^", (byte)0x1E)]
        [TestCase("CTRL-b", (byte)0x02)]
        [TestCase("ctrl-_", (byte)0x1F)]
        public void MenuKey_ReadsCtrlForms(string text, byte expected)
        {
            Assert.That(SharedSerialServerOptions.TryParseMenuKey(text, out byte key, out string? error), Is.True, error);
            Assert.That(key, Is.EqualTo(expected));
            Assert.That(SharedSerialServerOptions.TryParseMenuKey(SharedSerialServerOptions.MenuKeyText(key), out byte again, out _), Is.True);
            Assert.That(again, Is.EqualTo(key), "written back the way it is read");
        }

        /// <summary>The keys that cannot be the menu key.</summary>
        [TestCase("ctrl-]", "telnet clients keep it")]
        [TestCase("ctrl-m", "Enter")]
        [TestCase("ctrl-h", "backspace")]
        [TestCase("^", "not a menu key")]
        [TestCase("ctrl-1", "must be one of")]
        public void MenuKey_RefusesKeysThatCannotWork(string text, string why)
        {
            Assert.That(SharedSerialServerOptions.TryParseMenuKey(text, out _, out string? error), Is.False);
            Assert.That(error, Does.Contain(why));
        }

        /// <summary>
        /// The menu key filter: the key then M (either case) asks for the menu; the key twice sends
        /// one; the key then anything else sends both; other bytes pass straight through.
        /// </summary>
        [Test]
        public void MenuKeyFilter_HoldsTheKeyUntilTheNextShowsWhatWasMeant()
        {
            MenuKeyFilter filter = new MenuKeyFilter(0x1E);
            Span<byte> outBytes = stackalloc byte[2];

            Assert.That(filter.Feed((byte)'a', outBytes, out int n), Is.False);
            Assert.That(n == 1 && outBytes[0] == (byte)'a', Is.True);

            Assert.That(filter.Feed(0x1E, outBytes, out n), Is.False);
            Assert.That(n, Is.EqualTo(0), "held until the next key");
            Assert.That(filter.Feed((byte)'x', outBytes, out n), Is.False);
            Assert.That(n == 2 && outBytes[0] == 0x1E && outBytes[1] == (byte)'x', Is.True);

            filter.Feed(0x1E, outBytes, out _);
            Assert.That(filter.Feed(0x1E, outBytes, out n), Is.False);
            Assert.That(n == 1 && outBytes[0] == 0x1E, Is.True, "twice sends one");

            filter.Feed(0x1E, outBytes, out _);
            Assert.That(filter.Feed((byte)'M', outBytes, out n), Is.True, "then M: the menu");
            Assert.That(n, Is.EqualTo(0));
        }

        // ---- Helpers ----------------------------------------------------------------------

        private delegate bool Condition();

        // A machine's ports as the PC shows them: tty0 COM1 and tty2 COM3 shared, tty1 COM2 a terminal.
        private static CharacterDeviceManager NewMachine(out MachineConsole tty0, out MachineConsole tty1, out MachineConsole tty2)
        {
            CharacterDeviceManager mgr = new CharacterDeviceManager();
            tty0 = new MachineConsole("tty0", ConsoleKind.Serial) { DisplayName = "COM1" };
            tty1 = new MachineConsole("tty1", ConsoleKind.Serial) { DisplayName = "COM2" };
            tty2 = new MachineConsole("tty2", ConsoleKind.Serial) { DisplayName = "COM3" };
            mgr.RegisterDevice(tty0);
            mgr.RegisterDevice(tty1);
            mgr.RegisterDevice(tty2);
            mgr.SetConnection("tty0", CharacterDeviceManager.SharedSpec);
            mgr.SetConnection("tty2", CharacterDeviceManager.SharedSpec);
            return mgr;
        }

        private static TcpClient Connect(TelnetPortSelectorServer server)
        {
            TcpClient client = new TcpClient("127.0.0.1", server.Port);
            client.ReceiveTimeout = 50;
            return client;
        }

        private static void Send(TcpClient client, string text)
        {
            byte[] b = Encoding.ASCII.GetBytes(text);
            client.GetStream().Write(b, 0, b.Length);
        }

        // Plays the machine thread (ApplyPosted) while waiting for the condition.
        private static bool SpinUntil(CharacterDeviceManager mgr, Condition done)
        {
            Stopwatch watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < WaitMs)
            {
                mgr.ApplyPosted();
                if (done()) return true;
                System.Threading.Thread.Sleep(5);
            }
            mgr.ApplyPosted();
            return done();
        }

        // Reads until the text has arrived (or the wait ends), playing the machine thread meanwhile.
        // Telnet negotiation bytes decode as noise; the checks look at the plain text only.
        private static string ReadUntil(TcpClient client, CharacterDeviceManager mgr, string text)
        {
            StringBuilder sb = new StringBuilder();
            byte[] buf = new byte[512];
            Stopwatch watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < WaitMs)
            {
                mgr.ApplyPosted();
                try
                {
                    int n = client.GetStream().Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    sb.Append(Encoding.ASCII.GetString(buf, 0, n));
                    if (sb.ToString().Contains(text, StringComparison.Ordinal)) break;
                }
                catch (System.IO.IOException)
                {
                    // read timeout: nothing yet
                }
            }
            return sb.ToString();
        }

        // Reads until the server closes the connection.
        private static string ReadToEnd(TcpClient client, CharacterDeviceManager mgr)
        {
            StringBuilder sb = new StringBuilder();
            byte[] buf = new byte[512];
            Stopwatch watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < WaitMs)
            {
                mgr.ApplyPosted();
                try
                {
                    int n = client.GetStream().Read(buf, 0, buf.Length);
                    if (n <= 0) return sb.ToString();
                    sb.Append(Encoding.ASCII.GetString(buf, 0, n));
                }
                catch (System.IO.IOException)
                {
                    // read timeout: not closed yet
                }
            }
            Assert.Fail("the server did not close the connection; it said: " + sb);
            return sb.ToString();
        }
    }
}
