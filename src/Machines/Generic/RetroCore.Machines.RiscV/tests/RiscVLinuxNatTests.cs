//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using RetroCore.CPU.RiscV;
using RetroIO.Network.Nat;
using NUnit.Framework;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// The "done when" run of phase 1 of the built-in NAT (host networking design, section 10):
/// the RISC-V Linux guest with <c>net=nat</c> gets its address by DHCP, fetches a page from a
/// web server on this computer's 127.0.0.1 through the gateway 10.0.2.2, and resolves a name
/// through the name server 10.0.2.3.
/// </summary>
/// <remarks>
/// The name lookup uses the NAT's fallback (answers from this computer's resolver), so the
/// test does not depend on a name server or on the internet. Same images as
/// <see cref="RiscVLinuxTests"/>.
/// </remarks>
[TestFixture]
[NonParallelizable]
[Explicit("Boots Linux under OpenSBI: about 40 seconds. Run by name: dotnet test --filter FullyQualifiedName~RiscVLinuxNatTests")]
public class RiscVLinuxNatTests
{
    private const string Page = "hello from the host\n";

    [Test]
    public void Linux_OnTheNat_GetsAnAddressByDhcp_FetchesAHostPage_AndResolvesAName()
    {
        string firmware = RiscV64LinuxMachine.FirmwarePath();
        string kernel = RiscV64LinuxMachine.KernelPath();
        Assert.That(File.Exists(firmware) && File.Exists(kernel), Is.True, "images missing: " + firmware + ", " + kernel);
        RiscV64LinuxMachine machine = new RiscV64LinuxMachine();
        NatEthernetBackend nat = new NatEthernetBackend(new NatAddressPlan(), true, null, false);
        machine.Ethernet.SetBackend(nat);
        machine.Ethernet.Start();

        TcpListener web = new TcpListener(IPAddress.Loopback, 0);
        web.Start();
        int port = ((IPEndPoint)web.LocalEndpoint).Port;
        int served = 0;
        Thread server = new Thread(() =>
        {
            try
            {
                using TcpClient client = web.AcceptTcpClient();
                NetworkStream stream = client.GetStream();
                byte[] request = new byte[2048];
                int got = 0;
                while (got < request.Length)
                {
                    int n = stream.Read(request, got, request.Length - got);
                    if (n == 0) break;
                    got += n;
                    if (Encoding.ASCII.GetString(request, 0, got).Contains("\r\n\r\n", StringComparison.Ordinal)) break;
                }
                byte[] body = Encoding.ASCII.GetBytes(Page);
                byte[] head = Encoding.ASCII.GetBytes("HTTP/1.0 200 OK\r\nContent-Type: text/plain\r\nContent-Length: " + body.Length + "\r\n\r\n");
                stream.Write(head, 0, head.Length);
                stream.Write(body, 0, body.Length);
                Interlocked.Increment(ref served);
            }
            catch (SocketException)
            {
                // The listener was stopped before a connection came; the asserts say so.
            }
        }) { IsBackground = true };
        server.Start();

        try
        {
            StringBuilder text = new StringBuilder();
            machine.PrimaryConsole.OnByteOutput += b => text.Append((char)b);
            Assert.That(RunUntil(machine, text, "retrocore login: ", 6000), Is.True, Tail(text));
            text.Clear();
            Type(machine, "root\r");
            Assert.That(RunUntil(machine, text, "# ", 500), Is.True, "login:\n" + text);

            Assert.That(Command(machine, text, "ip link set eth0 up"), Is.EqualTo(""));
            // -s /bin/true: udhcpc reports the lease but does not set it; the test sets the
            // address it was given, so what is checked is the DHCP exchange itself.
            string dhcp = Command(machine, text, "udhcpc -i eth0 -n -q -s /bin/true");
            Assert.That(dhcp, Does.Contain("lease of 10.0.2.15 obtained"), dhcp);
            Assert.That(Command(machine, text, "ip addr add 10.0.2.15/24 dev eth0"), Is.EqualTo(""));
            Assert.That(Command(machine, text, "ip route add default via 10.0.2.2"), Is.EqualTo(""));

            string fetched = Command(machine, text, "wget -q -O - http://10.0.2.2:" + port + "/");
            Assert.That(fetched, Is.EqualTo(Page.Replace("\n", "\r\n")), "the page from this computer's 127.0.0.1:" + port);
            Assert.That(served, Is.EqualTo(1), "the host web server answered once");

            string lookup = Command(machine, text, "nslookup localhost 10.0.2.3");
            Assert.That(lookup, Does.Contain("127.0.0.1"), lookup);
            Assert.That(nat.Router!.Resolver!.Answered, Is.GreaterThanOrEqualTo(1), "the name server 10.0.2.3 answered");
            TestContext.Out.WriteLine(string.Join("\n", nat.DescribeStatus()));
        }
        finally
        {
            web.Stop();
            machine.Ethernet.Stop();
        }
    }

    // Types one command line and returns what it printed between the echoed line and the prompt.
    private static string Command(RiscVVirt machine, StringBuilder text, string line)
    {
        text.Clear();
        Type(machine, line + "\r");
        Assert.That(RunUntil(machine, text, "# ", 3000), Is.True, line + ":\n" + Tail(text));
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
    // host's engine does between frames (one poll is the NAT's unit of emulated time).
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
