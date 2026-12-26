//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroIO.Network.Ethernet;
using RetroCore.CPU.RiscV;
using NUnit.Framework;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// The link between emulators against the real other side: the RISC-V Linux guest and an
/// nd100x running SINTRAN III with COSMOS TCP/IP share one Ethernet segment over a TCP link,
/// and the Linux guest pings the ND (host-networking-design.md section 12.5).
/// </summary>
/// <remarks>
/// <para>nd100x must already be running with its Ethernet card on a TCP link that waits for a
/// peer (<c>net = listen:PORT</c> in its .ini, or <c>--eth0=listen:PORT</c>) and SINTRAN must
/// have printed "TELNET and TCP/IP in Ethernet II with Internet address ... started". The
/// nd100x repository's <c>config/nd100-eth.ini</c> and its <c>WD0-SINTRAN-M.IMG</c> give
/// 192.168.210.40 (nd100x docs/ETHERNET.md sections 5 and 6).</para>
/// <para>Test run parameters: <c>ndpeer</c> (the link, default <c>tcp:localhost:3094</c>),
/// <c>ndaddress</c> (the ND's IP address, default 192.168.210.40) and <c>guestaddress</c>
/// (the Linux guest's, default 192.168.210.50/24). Example:
/// <c>dotnet test --filter FullyQualifiedName~RiscVLinuxNd100xLinkTests -- TestRunParameters.Parameter(name=\"ndpeer\", value=\"tcp:localhost:3195\")</c>.</para>
/// </remarks>
[TestFixture]
[NonParallelizable]
[Explicit("Needs nd100x running SINTRAN with TCP/IP on a listening link, and boots Linux: about a minute. Run by name.")]
public class RiscVLinuxNd100xLinkTests
{
    [Test]
    public void Linux_OnATcpLinkToNd100x_PingsSintranAndLearnsTheNdCardAddress()
    {
        string peer = TestContext.Parameters.Get("ndpeer", "tcp:localhost:3094");
        string nd = TestContext.Parameters.Get("ndaddress", "192.168.210.40");
        string guest = TestContext.Parameters.Get("guestaddress", "192.168.210.50/24");
        string firmware = RiscV64LinuxMachine.FirmwarePath();
        string kernel = RiscV64LinuxMachine.KernelPath();
        Assert.That(File.Exists(firmware) && File.Exists(kernel), Is.True, "images missing: " + firmware + ", " + kernel);

        RiscV64LinuxMachine machine = new RiscV64LinuxMachine();
        IEthernetBackend link = CreateLink(peer);
        machine.Ethernet.SetBackend(link);
        machine.Ethernet.Start();
        try
        {
            StringBuilder text = new StringBuilder();
            machine.PrimaryConsole.OnByteOutput += b => text.Append((char)b);
            Assert.That(RunUntil(machine, text, "retrocore login: ", 6000), Is.True, Tail(text));
            if (link is TcpLinkBackend tcp)
            {
                Assert.That(tcp.IsLinkUp, Is.True, "the TCP link to nd100x (" + peer + ") is not up: is nd100x running with net = listen:PORT?");
            }
            text.Clear();
            Type(machine, "root\r");
            Assert.That(RunUntil(machine, text, "# ", 500), Is.True, "login:\n" + text);

            Command(machine, text, "ip link set eth0 up");
            Command(machine, text, "ip addr add " + guest + " dev eth0");
            string ping = Command(machine, text, "ping -c 4 -W 3 " + nd);
            TestContext.Out.WriteLine(ping);
            TestContext.Out.WriteLine(Counts(link));
            Assert.That(ping, Does.Contain("4 packets transmitted, 4 packets received"), ping);

            // The ND card's station address: 08-00-26 is Norsk Data's.
            string neigh = Command(machine, text, "ip neigh show " + nd);
            TestContext.Out.WriteLine(neigh);
            Assert.That(neigh, Does.Contain("lladdr 08:00:26"), neigh);
            TestContext.Out.WriteLine(Counts(link));

            // Optional: pings started on the ND side. With the run parameter readyfile, the test
            // writes that file and waits (up to ndwaitslices million instructions, default 3000)
            // until Linux has answered ndpings echo requests (default 4; Icmp InEchos in
            // /proc/net/snmp). On the ND: (TCP-IP)TCPIP-MONITOR, then its Ping command.
            string readyFile = TestContext.Parameters.Get("readyfile", string.Empty);
            if (readyFile.Length > 0)
            {
                int wanted = int.Parse(TestContext.Parameters.Get("ndpings", "4"), System.Globalization.CultureInfo.InvariantCulture);
                int waitSlices = int.Parse(TestContext.Parameters.Get("ndwaitslices", "3000"), System.Globalization.CultureInfo.InvariantCulture);
                const string InEchos = "awk '/^Icmp:/ { n++ } /^Icmp:/ && n == 2 { print $10 }' /proc/net/snmp";
                int before = int.Parse(Command(machine, text, InEchos).Trim(), System.Globalization.CultureInfo.InvariantCulture);
                File.WriteAllText(readyFile, "ready\n");
                int after = before;
                for (int round = 0; round < waitSlices / 100 && after - before < wanted; round++)
                {
                    RunUntil(machine, text, "\u0000never", 100);
                    after = int.Parse(Command(machine, text, InEchos).Trim(), System.Globalization.CultureInfo.InvariantCulture);
                }
                TestContext.Out.WriteLine("echo requests from the ND answered by Linux: " + (after - before));
                TestContext.Out.WriteLine(Counts(link));
                Assert.That(after - before, Is.GreaterThanOrEqualTo(wanted), "pings from the ND side");
            }
        }
        finally
        {
            machine.Ethernet.Stop();
        }
    }

    /// <summary>
    /// Three machines on one hub: Linux A runs the hub (<c>hub:PORT</c>, run parameter
    /// <c>hubport</c>, default 3196), Linux B and nd100x connect to it with
    /// <c>tcp:HOST:PORT</c>. Each Linux pings the other and the ND. Then the test waits (up to
    /// <c>ndwaitslices</c> million instructions per machine, default 600) for a TCP connect
    /// started on the ND side, by SINTRAN's TELNET client, to reach Linux A; <c>readyfile</c>
    /// names a file the test writes when it starts waiting.
    /// </summary>
    [Test]
    public void TwoLinuxGuestsAndNd100x_OnOneHub_PingEachOther()
    {
        int hubPort = int.Parse(TestContext.Parameters.Get("hubport", "3196"), System.Globalization.CultureInfo.InvariantCulture);
        string nd = TestContext.Parameters.Get("ndaddress", "192.168.210.40");
        int waitSlices = int.Parse(TestContext.Parameters.Get("ndwaitslices", "600"), System.Globalization.CultureInfo.InvariantCulture);
        string readyFile = TestContext.Parameters.Get("readyfile", string.Empty);

        RiscV64LinuxMachine a = new RiscV64LinuxMachine();
        RiscV64LinuxMachine b = new RiscV64LinuxMachine();
        TcpHubBackend hub = new TcpHubBackend(hubPort);
        TcpLinkBackend toHub = new TcpLinkBackend(false, "127.0.0.1", hubPort);
        a.Ethernet.SetBackend(hub);
        a.Ethernet.Start();
        b.Ethernet.SetBackend(toHub);
        b.Ethernet.Start();
        RiscV64LinuxMachine[] both = { a, b };
        try
        {
            StringBuilder ta = new StringBuilder();
            StringBuilder tb = new StringBuilder();
            a.PrimaryConsole.OnByteOutput += c => ta.Append((char)c);
            b.PrimaryConsole.OnByteOutput += c => tb.Append((char)c);
            Assert.That(RunBothUntil(both, ta, "retrocore login: ", 8000), Is.True, Tail(ta));
            Assert.That(RunBothUntil(both, tb, "retrocore login: ", 8000), Is.True, Tail(tb));
            Assert.That(hub.MemberCount, Is.EqualTo(2), "members on the hub: Linux B and nd100x expected");

            Login(both, a, ta);
            Login(both, b, tb);
            Setup(both, a, ta, "52:54:00:12:34:50", "192.168.210.50/24");
            Setup(both, b, tb, "52:54:00:12:34:51", "192.168.210.51/24");

            string aToNd = BothCommand(both, a, ta, "ping -c 4 -W 3 " + nd);
            string aToB = BothCommand(both, a, ta, "ping -c 4 -W 3 192.168.210.51");
            string bToNd = BothCommand(both, b, tb, "ping -c 4 -W 3 " + nd);
            string bToA = BothCommand(both, b, tb, "ping -c 4 -W 3 192.168.210.50");
            TestContext.Out.WriteLine("A -> ND:\n" + aToNd + "\nA -> B:\n" + aToB + "\nB -> ND:\n" + bToNd + "\nB -> A:\n" + bToA);
            TestContext.Out.WriteLine(Counts(hub) + "; " + Counts(toHub));
            Assert.That(aToNd, Does.Contain("4 packets received"), "A -> ND");
            Assert.That(aToB, Does.Contain("4 packets received"), "A -> B");
            Assert.That(bToNd, Does.Contain("4 packets received"), "B -> ND");
            Assert.That(bToA, Does.Contain("4 packets received"), "B -> A");

            // The ND side starts a connection. This BusyBox has no TCP server at all (no nc,
            // telnetd or httpd: "which" finds none), so nothing on Linux A accepts it; what
            // shows the ND's SYN arrived is the reset Linux A's kernel sends back (Tcp OutRsts
            // in /proc/net/snmp goes up), and SINTRAN's TELNET client printing "Connection
            // refused". The ND side types: (TCP-IP)TELNET-CLIEN-D01, then OPEN 192.168.210.50 2323.
            const string OutRsts = "awk '/^Tcp:/ { n++ } /^Tcp:/ && n == 2 { print $15 }' /proc/net/snmp";
            TestContext.Out.WriteLine("listeners: [" + BothCommand(both, a, ta, "which nc telnetd httpd") + "]");
            int before = int.Parse(BothCommand(both, a, ta, OutRsts).Trim(), System.Globalization.CultureInfo.InvariantCulture);
            if (readyFile.Length > 0)
            {
                File.WriteAllText(readyFile, "ready\n");
            }
            int after = before;
            for (int round = 0; round < waitSlices / 100 && after == before; round++)
            {
                RunBothUntil(both, ta, "\u0000never", 100);
                after = int.Parse(BothCommand(both, a, ta, OutRsts).Trim(), System.Globalization.CultureInfo.InvariantCulture);
            }
            TestContext.Out.WriteLine("Linux A TCP resets sent: " + before + " before, " + after + " after the ND's connect");
            TestContext.Out.WriteLine(Counts(hub) + "; " + Counts(toHub));
            Assert.That(after, Is.GreaterThan(before), "no TCP connect from the ND side reached Linux A");
        }
        finally
        {
            a.Ethernet.Stop();
            b.Ethernet.Stop();
        }
    }

    private static void Login(RiscV64LinuxMachine[] both, RiscVVirt m, StringBuilder text)
    {
        text.Clear();
        Type(m, "root\r");
        Assert.That(RunBothUntil(both, text, "# ", 1000), Is.True, "login:\n" + text);
    }

    private static void Setup(RiscV64LinuxMachine[] both, RiscVVirt m, StringBuilder text, string mac, string address)
    {
        // Both guests start with the same card address; one is changed before the link is up.
        BothCommand(both, m, text, "ip link set eth0 address " + mac);
        BothCommand(both, m, text, "ip link set eth0 up");
        BothCommand(both, m, text, "ip addr add " + address + " dev eth0");
    }

    private static string BothCommand(RiscV64LinuxMachine[] both, RiscVVirt m, StringBuilder text, string line)
    {
        text.Clear();
        Type(m, line + "\r");
        Assert.That(RunBothUntil(both, text, "# ", 8000), Is.True, line + ":\n" + Tail(text));
        string all = text.ToString();
        string echo = line + "\r\n";
        Assert.That(all.StartsWith(echo, StringComparison.Ordinal), Is.True, "echo of " + line + ":\n" + all);
        return all.Substring(echo.Length, all.Length - echo.Length - 2);
    }

    // Both machines run in turn, one million instructions each per slice.
    private static bool RunBothUntil(RiscV64LinuxMachine[] both, StringBuilder text, string expected, int slices)
    {
        for (int slice = 0; slice < slices; slice++)
        {
            for (int i = 0; i < both.Length; i++)
            {
                both[i].Run(1_000_000);
                both[i].Ethernet.Poll();
            }
            if (text.Length >= expected.Length && text.ToString(text.Length - expected.Length, expected.Length) == expected) return true;
        }
        return false;
    }

    private static IEthernetBackend CreateLink(string spec)
    {
        EthernetLinks.RegisterFactories();
        IEthernetBackend? link = EthernetBackends.Create(spec);
        // udpinterface: the local address multicast is sent and joined on (for nd100x in WSL,
        // the Windows side of the WSL adapter); without it the backend picks one itself.
        string nic = TestContext.Parameters.Get("udpinterface", string.Empty);
        if (link is UdpMulticastBackend udp && nic.Length > 0)
        {
            link = new UdpMulticastBackend(udp.Group, udp.Port, System.Net.IPAddress.Parse(nic));
        }
        Assert.That(link, Is.Not.Null, "not a link spec: " + spec);
        return link!;
    }

    private static string Counts(IEthernetBackend link)
    {
        if (link is TcpLinkBackend tcp)
        {
            return "tcp link: sent " + tcp.FramesSent + ", received " + tcp.FramesReceived + ", links up " + tcp.LinksUp;
        }
        if (link is UdpMulticastBackend udp)
        {
            return "udp " + udp.Group + ":" + udp.Port + " on " + udp.InterfaceAddress + ": sent " + udp.FramesSent
                + ", received " + udp.FramesReceived + ", own echoes dropped " + udp.OwnEchoesDropped + ", send failures " + udp.SendFailures;
        }
        if (link is TcpHubBackend hub)
        {
            return "hub port " + hub.Port + ": members " + hub.MemberCount + ", frames from members " + hub.FramesForwarded;
        }
        return link.GetType().Name;
    }

    // Types one command line and returns what it printed between the echoed line and the prompt.
    private static string Command(RiscVVirt machine, StringBuilder text, string line)
    {
        text.Clear();
        Type(machine, line + "\r");
        Assert.That(RunUntil(machine, text, "# ", 6000), Is.True, line + ":\n" + Tail(text));
        string all = text.ToString();
        string echo = line + "\r\n";
        Assert.That(all.StartsWith(echo, StringComparison.Ordinal), Is.True, "echo of " + line + ":\n" + all);
        return all.Substring(echo.Length, all.Length - echo.Length - 2);
    }

    private static void Type(RiscVVirt machine, string line)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(line);
        for (int i = 0; i < bytes.Length; i++)
        {
            Assert.That(machine.PrimaryConsole.TryWriteByte(bytes[i]), Is.True, "console took byte " + i);
        }
    }

    private static string Tail(StringBuilder text)
    {
        return text.Length <= 6000 ? text.ToString() : text.ToString(text.Length - 6000, 6000);
    }

    // One million instructions per slice, the Ethernet manager polled between slices as the
    // host's engine does between frames.
    private static bool RunUntil(RiscVVirt machine, StringBuilder text, string expected, int slices)
    {
        for (int slice = 0; slice < slices; slice++)
        {
            machine.Run(1_000_000);
            machine.Ethernet.Poll();
            if (text.Length >= expected.Length && text.ToString(text.Length - expected.Length, expected.Length) == expected) return true;
        }
        return false;
    }
}
