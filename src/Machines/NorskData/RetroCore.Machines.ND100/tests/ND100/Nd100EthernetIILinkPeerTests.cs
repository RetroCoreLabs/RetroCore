//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd100EthernetIILinkPeerTests.cs
// PURPOSE: The legacy ND-100 as the far end of a link between emulators. It boots
//          SINTRAN III VSX/500 M with COSMOS TCP/IP from a Winchester pack, puts the
//          Ethernet II card on a TCP link that waits for a peer (default listen:3197),
//          and keeps running while a NuGet machine on that link pings it.
//
//   The NuGet side is HackerCorpLabs.Emulation.Machines.RiscV/tests/
//   RiscVLinuxNd100xLinkTests.cs (run parameter ndpeer=tcp:localhost:3197); the run is
//   recorded in Nuget/_shared/docs/architecture/host-networking-design.md section 12.5.
//
//   Run parameters (dotnet test ... -- TestRunParameters.Parameter(name="...", value="...")):
//     image    the Winchester pack (required; the same WD0-SINTRAN-M.IMG nd100x uses,
//              which starts TCP/IP at 192.168.210.40 by itself). Read into memory only.
//     link     the card's network, default listen:3197 (any --net= value, LanceHostLink.SpecHelp).
//     seconds  how long to keep running after TCP/IP has started, default 600.
//     stopfile when this file appears the run ends early.
//
//   The test asserts that SINTRAN started TCP/IP on the card and that, while it ran,
//   a peer connected and frames crossed the link both ways. [Explicit]: long, and it
//   needs a peer.
// ============================================================================

using System;
using System.IO;
using System.Text;
using System.Threading;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    [TestFixture]
    [NonParallelizable]
    [Explicit("Boots SINTRAN III with TCP/IP and waits for a peer on a TCP link. Run by name with the image run parameter.")]
    // One object per test. Otherwise NUnit runs every test of the class on one object, and the
    // console text of the test before is still in _console: this test then finds that machine's
    // prompt at once and types before its own machine has started, so every test after the
    // first one of a class run is red, while each passes alone (measured 2026-12-29).
    [FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
    public class Nd100EthernetIILinkPeerTests
    {
        private const uint MemoryKB = 4096;
        private const int BatchCycles = 200_000;

        private readonly StringBuilder _console = new StringBuilder();
        private readonly object _consoleLock = new object();

        [Test]
        public void Sintran_TcpIpOnALinkToAnotherEmulator_FramesCrossBothWays()
        {
            string image = TestContext.Parameters.Get("image", string.Empty);
            string spec = TestContext.Parameters.Get("link", "listen:3197");
            int seconds = int.Parse(TestContext.Parameters.Get("seconds", "600"), System.Globalization.CultureInfo.InvariantCulture);
            string stopFile = TestContext.Parameters.Get("stopfile", string.Empty);
            Assert.That(File.Exists(image), Is.True, "run parameter image must name the Winchester pack: '" + image + "'");
            byte[] data = File.ReadAllBytes(image);

            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);

            ND100Machine machine = new ND100Machine(MachineEnvironment.Test);
            Assert.That(machine.SetCpuConfigValue("memory", MemoryKB.ToString()), Is.True);
            Assert.That(machine.ApplyCpuConfig(), Is.True);
            machine.CreateAndRegisterDevice("FX", 0);
            machine.CreateAndRegisterDevice("SMD", 0);
            machine.CreateAndRegisterDevice("WD", 0);
            NDBusEthernetII eth = (NDBusEthernetII)machine.CreateAndRegisterDevice("ETH", 0);

            // The card goes on the link through the same path as an INI line or 'device add ETH 0
            // --net=...' (LanceHostLink: RetroIO backend + EthernetManager), and the frames are
            // counted by the card itself: TxPackets on the LANCE's transmit, RxPackets on every
            // frame handed to the LANCE.
            Assert.That(eth.AttachNetwork(spec, out string netMessage), Is.True, netMessage);
            TestContext.Out.WriteLine(netMessage);

            machine.ConnectionManager.OnActiveConsoleOutput += (id, c) => { lock (_consoleLock) _console.Append(c); };
            Assert.That(machine.AttachDeviceFile("HD0", image, data, loadBootStrap: false), Is.True, machine.LastAttachError);
            int boot = machine.LoadBootStrapperFromDevice("HD0");
            Assert.That(boot, Is.GreaterThanOrEqualTo(0), "Winchester boot did not load");
            var devs = machine.systemBus?.GetIODevices16();
            if (devs != null)
            {
                for (int i = 0; i < devs.Count; i++)
                {
                    if (devs[i] is NDBusRTC rtc) rtc.WallClockPacing = true;
                }
            }

            try
            {
                bool first = true;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (!Console().Contains("TCP/IP in Ethernet II with Internet address") && sw.Elapsed.TotalMinutes < 10)
                {
                    machine.Run(first ? (uint)boot : 0u, BatchCycles);
                    first = false;
                }
                string started = Console();
                Assert.That(started, Does.Contain("TCP/IP in Ethernet II with Internet address"), Tail(started));
                TestContext.Out.WriteLine("TCP/IP started after " + sw.Elapsed.TotalSeconds.ToString("F0") + " s on " + eth.NetworkDescription);

                sw.Restart();
                while (sw.Elapsed.TotalSeconds < seconds && (stopFile.Length == 0 || !File.Exists(stopFile)))
                {
                    machine.Run(0u, BatchCycles);
                }
                long sent = eth.TxPackets;
                long received = eth.RxPackets;
                TestContext.Out.WriteLine("link " + eth.NetworkDescription + ": frames sent by the card " + sent + ", received " + received);
                Assert.That(received, Is.GreaterThan(0), "no frame came in on the link");
                Assert.That(sent, Is.GreaterThan(0), "the card sent no frame on the link");
            }
            finally
            {
                eth.DetachNetwork();
            }
        }


        /// <summary>
        /// SINTRAN on the built-in NAT (<c>--net=nat</c>) pings the NAT's gateway 10.0.2.2 from
        /// <c>(TCP-IP)TCPIP-MONITOR:PROG</c>, typed at the ND console, and counts the <c>OK</c>
        /// answers. Run parameters: <c>natimage</c>, a copy of the pack whose
        /// <c>(SYSTEM)AIP-CONFIG:SYMB</c> gives the card 10.0.2.15 with gateway 10.0.2.2 (and
        /// <c>AIP-HOSTS:SYMB</c> the same address; SINTRAN reads both); <c>pings</c>, default 4.
        /// The monitor's <c>Ping</c> asks "Name of remote machine.", sends one echo request and
        /// prints <c>OK</c> or <c>No contact</c>. <c>pingtarget</c>: the address pinged, default 10.0.2.2.
        /// </summary>
        [Test]
        public void Sintran_OnTheBuiltInNat_PingsTheGateway()
        {
            string image = TestContext.Parameters.Get("natimage", string.Empty);
            int pings = int.Parse(TestContext.Parameters.Get("pings", "4"), System.Globalization.CultureInfo.InvariantCulture);
            // pingtarget: default the NAT gateway. Another address on 10.0.2.0/24 that nobody answers
            // (10.0.2.77) must turn the test red: that is how it was shown to fail (2026-11-23).
            string target = TestContext.Parameters.Get("pingtarget", "10.0.2.2");
            Assert.That(File.Exists(image), Is.True, "run parameter natimage must name a pack set up for 10.0.2.15: '" + image + "'");
            byte[] data = File.ReadAllBytes(image);

            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);

            ND100Machine machine = new ND100Machine(MachineEnvironment.Test);
            Assert.That(machine.SetCpuConfigValue("memory", MemoryKB.ToString()), Is.True);
            Assert.That(machine.ApplyCpuConfig(), Is.True);
            machine.CreateAndRegisterDevice("FX", 0);
            machine.CreateAndRegisterDevice("SMD", 0);
            machine.CreateAndRegisterDevice("WD", 0);
            NDBusEthernetII eth = (NDBusEthernetII)machine.CreateAndRegisterDevice("ETH", 0);
            Assert.That(eth.AttachNetwork("nat", out string netMessage), Is.True, netMessage);
            TestContext.Out.WriteLine(netMessage);

            machine.ConnectionManager.OnActiveConsoleOutput += (id, c) => { lock (_consoleLock) _console.Append(c); };
            Assert.That(machine.AttachDeviceFile("HD0", image, data, loadBootStrap: false), Is.True, machine.LastAttachError);
            int boot = machine.LoadBootStrapperFromDevice("HD0");
            Assert.That(boot, Is.GreaterThanOrEqualTo(0), "Winchester boot did not load");
            var devs = machine.systemBus?.GetIODevices16();
            if (devs != null)
            {
                for (int i = 0; i < devs.Count; i++)
                {
                    if (devs[i] is NDBusRTC rtc) rtc.WallClockPacing = true;
                }
            }

            try
            {
                machine.Run((uint)boot, BatchCycles);
                Assert.That(RunUntil(machine, 0, "TCP/IP in Ethernet II with Internet address", 600), Is.True, Tail(Console()));
                TestContext.Out.WriteLine("TCP/IP started on " + eth.NetworkDescription);

                // The boot batch job is not finished at the first "TCP/IP ... started": it starts
                // the TCP gateway again and ends with the FTP server. A monitor started before
                // that answers "Could NOT Connect to TCP" (seen 2026-11-23), so wait for the FTP
                // server's banner, the last line of the boot.
                Assert.That(RunUntil(machine, 0, "FTP-SERVER ND-", 300), Is.True, Tail(Console()));

                // Log in as SYSTEM with the blank password, then start the monitor.
                int at = ConsoleLength();
                Type(machine, "\u001b");
                Assert.That(RunUntil(machine, at, "ENTER", 60), Is.True, Tail(Console()));
                at = ConsoleLength();
                Type(machine, "SYSTEM\r");
                Assert.That(RunUntil(machine, at, "PASSWORD", 60), Is.True, Tail(Console()));
                at = ConsoleLength();
                Type(machine, "\r");
                Assert.That(RunUntil(machine, at, "@", 60), Is.True, Tail(Console()));
                at = ConsoleLength();
                Type(machine, "(TCP-IP)TCPIP-MONITOR\r");
                RunUntil(machine, at, "\u0000never", 10);

                int ok = 0;
                for (int i = 0; i < pings; i++)
                {
                    at = ConsoleLength();
                    Type(machine, "PING\r");
                    Assert.That(RunUntil(machine, at, "remote machine", 60), Is.True, Tail(Console()));
                    at = ConsoleLength();
                    Type(machine, target + "\r");
                    bool answered = RunUntilAny(machine, at, "OK", "No contact", 120);
                    string reply = Console().Substring(at);
                    TestContext.Out.WriteLine("ping " + (i + 1) + ": " + reply.Trim());
                    Assert.That(answered, Is.True, "the monitor printed neither OK nor No contact:\n" + Tail(Console()));
                    if (reply.Contains("OK")) ok++;
                }
                TestContext.Out.WriteLine("pings to " + target + " answered OK: " + ok + " of " + pings + "; " + eth.NetworkDescription
                    + "; frames sent " + eth.TxPackets + ", received " + eth.RxPackets);
                Assert.That(ok, Is.EqualTo(pings), Tail(Console()));
            }
            finally
            {
                eth.DetachNetwork();
            }
        }

        /// <summary>
        /// SINTRAN on any network, seen from this computer and from the ND side. Boots the pack
        /// (run parameter <c>image</c>, a copy whose AIP-CONFIG / AIP-HOSTS give the card an address
        /// on that network) with the card on <c>net</c> (any --net= value, e.g.
        /// <c>pcap:ND-Loopback</c> or <c>nat</c>), waits for the end of the boot (the FTP server's
        /// banner), then, each only when its parameter is set:
        /// <list type="bullet">
        /// <item><c>hostping</c>: this computer pings that address (the Windows network stack,
        /// <c>hostpings</c> echo requests, default 4) while the machine runs; every one must answer.</item>
        /// <item><c>forward</c> (card on <c>nat</c>): a port forward, the text of <c>NET forward</c>,
        /// e.g. <c>tcp 127.0.0.1:2323 23</c>.</item>
        /// <item><c>telnetport</c>: a TELNET session from this computer to 127.0.0.1 on that port
        /// (through the forward): it must show SINTRAN's ENTER prompt and log in as SYSTEM with the
        /// blank password, up to the @ prompt.</item>
        /// <item><c>pingtarget</c>: SINTRAN pings it from <c>(TCP-IP)TCPIP-MONITOR</c> typed at the
        /// console, <c>pings</c> times (default 4); <c>pingexpect</c> of them (default all) must print OK.</item>
        /// </list>
        /// </summary>
        [Test]
        public void Sintran_OnANetwork_AnswersThisComputerAndPings()
        {
            string image = TestContext.Parameters.Get("image", string.Empty);
            string net = TestContext.Parameters.Get("net", string.Empty);
            string hostPing = TestContext.Parameters.Get("hostping", string.Empty);
            int hostPings = int.Parse(TestContext.Parameters.Get("hostpings", "4"), System.Globalization.CultureInfo.InvariantCulture);
            // hostpingfirst=true: ping from this computer right after the boot, before SINTRAN is
            // asked to send anything (a pcap backend that only learns the card from its frames
            // drops those pings; the link now tells it the card's address up front).
            bool hostPingFirst = bool.Parse(TestContext.Parameters.Get("hostpingfirst", "false"));
            string forward = TestContext.Parameters.Get("forward", string.Empty);
            int telnetPort = int.Parse(TestContext.Parameters.Get("telnetport", "0"), System.Globalization.CultureInfo.InvariantCulture);
            string target = TestContext.Parameters.Get("pingtarget", string.Empty);
            int pings = int.Parse(TestContext.Parameters.Get("pings", "4"), System.Globalization.CultureInfo.InvariantCulture);
            // pingexpect: how many of those must print OK, default all. A host that drops echo requests
            // (Windows with no inbound ICMPv4 echo rule) answers none; the pings still make the card send.
            int pingExpect = int.Parse(TestContext.Parameters.Get("pingexpect", pings.ToString(System.Globalization.CultureInfo.InvariantCulture)), System.Globalization.CultureInfo.InvariantCulture);
            Assert.That(File.Exists(image), Is.True, "run parameter image must name a copy of the pack: '" + image + "'");
            Assert.That(net.Length, Is.GreaterThan(0), "run parameter net must name the network (any --net= value)");
            byte[] data = File.ReadAllBytes(image);

            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);

            ND100Machine machine = new ND100Machine(MachineEnvironment.Test);
            Assert.That(machine.SetCpuConfigValue("memory", MemoryKB.ToString()), Is.True);
            Assert.That(machine.ApplyCpuConfig(), Is.True);
            machine.CreateAndRegisterDevice("FX", 0);
            machine.CreateAndRegisterDevice("SMD", 0);
            machine.CreateAndRegisterDevice("WD", 0);
            NDBusEthernetII eth = (NDBusEthernetII)machine.CreateAndRegisterDevice("ETH", 0);
            Assert.That(eth.AttachNetwork(net, out string netMessage), Is.True, netMessage);
            TestContext.Out.WriteLine(netMessage);

            machine.ConnectionManager.OnActiveConsoleOutput += (id, c) => { lock (_consoleLock) _console.Append(c); };
            Assert.That(machine.AttachDeviceFile("HD0", image, data, loadBootStrap: false), Is.True, machine.LastAttachError);
            int boot = machine.LoadBootStrapperFromDevice("HD0");
            Assert.That(boot, Is.GreaterThanOrEqualTo(0), "Winchester boot did not load");
            var devs = machine.systemBus?.GetIODevices16();
            if (devs != null)
            {
                for (int i = 0; i < devs.Count; i++)
                {
                    if (devs[i] is NDBusRTC rtc) rtc.WallClockPacing = true;
                }
            }

            try
            {
                machine.Run((uint)boot, BatchCycles);
                Assert.That(RunUntil(machine, 0, "TCP/IP in Ethernet II with Internet address", 600), Is.True, Tail(Console()));
                Assert.That(RunUntil(machine, 0, "FTP-SERVER ND-", 300), Is.True, Tail(Console()));
                TestContext.Out.WriteLine("boot done on " + eth.NetworkDescription);

                if (hostPing.Length > 0 && hostPingFirst)
                {
                    TestContext.Out.WriteLine("card frames sent before the pings from this computer: " + eth.TxPackets);
                    PingFromThisComputer(machine, eth, hostPing, hostPings);
                }

                if (forward.Length > 0)
                {
                    bool added = eth.ForwardNetwork(forward, out string[] lines);
                    TestContext.Out.WriteLine(string.Join("\n", lines));
                    Assert.That(added, Is.True, string.Join("\n", lines));
                }

                if (telnetPort > 0)
                {
                    TelnetLogin session = new TelnetLogin(telnetPort);
                    System.Threading.Tasks.Task<bool> login = System.Threading.Tasks.Task.Run(() => session.Run());
                    RunWhile(machine, login, 180);
                    TestContext.Out.WriteLine("TELNET transcript:\n" + session.Transcript);
                    TestContext.Out.WriteLine("after telnet: " + eth.NetworkDescription);
                    Assert.That(login.IsCompleted && login.Result, Is.True,
                        "TELNET login to 127.0.0.1:" + telnetPort + " (" + session.Failure + "):\n" + session.Transcript);
                }

                if (target.Length > 0)
                {
                    int at = ConsoleLength();
                    Type(machine, "\u001b");
                    Assert.That(RunUntil(machine, at, "ENTER", 60), Is.True, Tail(Console()));
                    at = ConsoleLength();
                    Type(machine, "SYSTEM\r");
                    Assert.That(RunUntil(machine, at, "PASSWORD", 60), Is.True, Tail(Console()));
                    at = ConsoleLength();
                    Type(machine, "\r");
                    Assert.That(RunUntil(machine, at, "@", 60), Is.True, Tail(Console()));
                    at = ConsoleLength();
                    Type(machine, "(TCP-IP)TCPIP-MONITOR\r");
                    RunUntil(machine, at, "\u0000never", 10);
                    int ok = 0;
                    for (int i = 0; i < pings; i++)
                    {
                        at = ConsoleLength();
                        Type(machine, "PING\r");
                        Assert.That(RunUntil(machine, at, "remote machine", 60), Is.True, Tail(Console()));
                        at = ConsoleLength();
                        Type(machine, target + "\r");
                        bool printed = RunUntilAny(machine, at, "OK", "No contact", 120);
                        string reply = Console().Substring(at);
                        TestContext.Out.WriteLine("ND ping " + (i + 1) + ": " + reply.Trim());
                        Assert.That(printed, Is.True, "the monitor printed neither OK nor No contact:\n" + Tail(Console()));
                        if (reply.Contains("OK")) ok++;
                    }
                    TestContext.Out.WriteLine("pings from SINTRAN to " + target + " answered OK: " + ok + " of " + pings);
                    Assert.That(ok, Is.EqualTo(pingExpect), Tail(Console()));
                }

                // Pings from this computer come after the ND side has sent: RetroIO's pcap backend
                // passes only broadcast and multicast to a card that has not sent a frame yet, and
                // drops unicast for it even when this computer still knows its MAC (Nuget/BUGS.md).
                if (hostPing.Length > 0 && !hostPingFirst)
                {
                    PingFromThisComputer(machine, eth, hostPing, hostPings);
                }

                TestContext.Out.WriteLine(eth.NetworkDescription + "; frames sent " + eth.TxPackets + ", received " + eth.RxPackets);
            }
            finally
            {
                eth.DetachNetwork();
            }
        }

        /// <summary>Pings the ND from this computer while the machine runs; all must be answered.</summary>
        private static void PingFromThisComputer(ND100Machine machine, NDBusEthernetII eth, string hostPing, int hostPings)
        {
            System.Threading.Tasks.Task<int> answered = System.Threading.Tasks.Task.Run(() => HostPings(hostPing, hostPings));
            RunWhile(machine, answered, 120);
            Assert.That(answered.IsCompleted, Is.True, "the pings from this computer did not finish");
            TestContext.Out.WriteLine("pings from this computer to " + hostPing + " answered: " + answered.Result + " of " + hostPings);
            TestContext.Out.WriteLine("card: sent " + eth.TxPackets + ", received " + eth.RxPackets + ", padded " + eth.RuntFramesPadded
                + "; LANCE accepted " + eth.Lance.RxAccepted + ", filtered " + eth.Lance.RxFiltered + ", missed " + eth.Lance.RxMissed
                + "; " + eth.NetworkDescription);
            Assert.That(answered.Result, Is.EqualTo(hostPings), "pings from this computer to " + hostPing);
        }

        /// <summary>Pings <paramref name="address"/> from this computer's own network stack and
        /// counts the replies (3 s each).</summary>
        private static int HostPings(string address, int count)
        {
            int replies = 0;
            using (System.Net.NetworkInformation.Ping ping = new System.Net.NetworkInformation.Ping())
            {
                for (int i = 0; i < count; i++)
                {
                    System.Net.NetworkInformation.PingReply r = ping.Send(address, 3000);
                    TestContext.Progress.WriteLine("host ping " + (i + 1) + ": " + r.Status + " " + r.RoundtripTime + " ms");
                    if (r.Status == System.Net.NetworkInformation.IPStatus.Success) replies++;
                }
            }
            return replies;
        }

        /// <summary>Runs the machine while <paramref name="work"/> (host side, another thread) runs,
        /// at most <paramref name="seconds"/> of host time.</summary>
        private static void RunWhile(ND100Machine machine, System.Threading.Tasks.Task work, int seconds)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (!work.IsCompleted && sw.Elapsed.TotalSeconds < seconds)
            {
                machine.Run(0u, BatchCycles);
            }
        }

        /// <summary>Runs the machine until <paramref name="text"/> appears in the console after
        /// offset <paramref name="from"/>, or <paramref name="seconds"/> of host time pass.</summary>
        private bool RunUntil(ND100Machine machine, int from, string text, int seconds)
        {
            return RunUntilAny(machine, from, text, text, seconds);
        }

        /// <summary>Runs the machine until either text appears after <paramref name="from"/>.</summary>
        private bool RunUntilAny(ND100Machine machine, int from, string a, string b, int seconds)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < seconds)
            {
                string seen = Console();
                if (seen.IndexOf(a, from, StringComparison.Ordinal) >= 0 || seen.IndexOf(b, from, StringComparison.Ordinal) >= 0)
                    return true;
                machine.Run(0u, BatchCycles);
            }
            return false;
        }

        /// <summary>Types text at the ND console.</summary>
        private static void Type(ND100Machine machine, string text)
        {
            for (int i = 0; i < text.Length; i++)
                machine.SerialDataOutput(text[i]);
        }

        private int ConsoleLength()
        {
            lock (_consoleLock) return _console.Length;
        }
        private string Console()
        {
            lock (_consoleLock) return _console.ToString();
        }

        private static string Tail(string text)
        {
            return text.Length <= 4000 ? text : text.Substring(text.Length - 4000);
        }

        /// <summary>
        /// A TELNET client from this computer that logs in to SINTRAN as SYSTEM with the blank
        /// password. It refuses every option the server asks for except echo and suppress-go-ahead
        /// (RFC 854 / 857 / 858: DO x is answered WONT x, WILL x is answered DONT x, WILL ECHO and
        /// WILL SUPPRESS-GO-AHEAD are answered DO), and sends a line end as CR NUL (RFC 854).
        /// Runs on its own thread while the test thread runs the machine.
        /// </summary>
        private sealed class TelnetLogin
        {
            private const byte Iac = 255, Dont = 254, Do = 253, Wont = 252, Will = 251, Sb = 250, Se = 240;
            private const byte OptEcho = 1, OptSuppressGoAhead = 3;

            private readonly int _port;
            private readonly StringBuilder _text = new StringBuilder();
            private readonly object _lock = new object();

            public TelnetLogin(int port)
            {
                _port = port;
            }

            /// <summary>Everything the server printed, options removed.</summary>
            public string Transcript
            {
                get { lock (_lock) return _text.ToString(); }
            }

            /// <summary>Which step did not happen, when <see cref="Run"/> returned false.</summary>
            public string Failure { get; private set; } = string.Empty;

            /// <summary>Connects, waits for ENTER, logs in, waits for @. True when all of it happened.</summary>
            public bool Run()
            {
                try
                {
                    using (System.Net.Sockets.TcpClient client = new System.Net.Sockets.TcpClient())
                    {
                        client.Connect(System.Net.IPAddress.Loopback, _port);
                        System.Net.Sockets.NetworkStream s = client.GetStream();
                        s.ReadTimeout = 500;
                        int from = 0;
                        if (!WaitFor(s, from, "ENTER", 20))
                        {
                            // The console needs ESC first; a TELNET line may as well.
                            Send(s, new byte[] { 0x1B });
                            if (!WaitFor(s, from, "ENTER", 40))
                            {
                                Failure = "no ENTER prompt";
                                return false;
                            }
                        }
                        from = Transcript.Length;
                        Send(s, Encoding.ASCII.GetBytes("SYSTEM\r\0"));
                        if (!WaitFor(s, from, "PASSWORD", 40))
                        {
                            Failure = "no PASSWORD prompt";
                            return false;
                        }
                        from = Transcript.Length;
                        Send(s, new byte[] { (byte)'\r', 0 });
                        if (!WaitFor(s, from, "@", 40))
                        {
                            Failure = "no @ prompt after the password";
                            return false;
                        }
                        from = Transcript.Length;
                        Send(s, Encoding.ASCII.GetBytes("LOGOUT\r\0"));
                        WaitFor(s, from, "\u0000never", 5);
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    Failure = ex.GetType().Name + ": " + ex.Message;
                    return false;
                }
            }

            private static void Send(System.Net.Sockets.NetworkStream s, byte[] bytes)
            {
                s.Write(bytes, 0, bytes.Length);
                s.Flush();
            }

            // Reads until text appears after offset from, or seconds pass. Answers options as it goes.
            private bool WaitFor(System.Net.Sockets.NetworkStream s, int from, string text, int seconds)
            {
                byte[] buf = new byte[512];
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (sw.Elapsed.TotalSeconds < seconds)
                {
                    string seen = Transcript;
                    if (from <= seen.Length && seen.IndexOf(text, from, StringComparison.Ordinal) >= 0)
                        return true;
                    int n;
                    try
                    {
                        n = s.Read(buf, 0, buf.Length);
                    }
                    catch (System.IO.IOException)
                    {
                        continue; // read time-out: nothing yet
                    }
                    if (n <= 0)
                        return false;
                    Take(s, buf, n);
                }
                return false;
            }

            private int _state; // 0 text, 1 after IAC, 2 after DO/DONT/WILL/WONT, 3 in SB
            private byte _verb;

            private void Take(System.Net.Sockets.NetworkStream s, byte[] buf, int n)
            {
                for (int i = 0; i < n; i++)
                {
                    byte b = buf[i];
                    switch (_state)
                    {
                        case 0:
                            if (b == Iac) _state = 1;
                            else lock (_lock) _text.Append((char)(b & 0x7F));
                            break;
                        case 1:
                            if (b == Do || b == Dont || b == Will || b == Wont) { _verb = b; _state = 2; }
                            else if (b == Sb) _state = 3;
                            else if (b == Iac) { lock (_lock) _text.Append((char)0x7F); _state = 0; }
                            else _state = 0;
                            break;
                        case 2:
                            if (_verb == Do) Send(s, new byte[] { Iac, Wont, b });
                            else if (_verb == Will) Send(s, new byte[] { Iac, (b == OptEcho || b == OptSuppressGoAhead) ? Do : Dont, b });
                            _state = 0;
                            break;
                        case 3:
                            if (b == Se) _state = 0;
                            break;
                    }
                }
            }
        }
    }
}
