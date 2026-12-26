//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using RetroCore.CPU.RiscV;
using RetroIO.Network.Nat;
using NUnit.Framework;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// Phase 2 of the built-in NAT (host networking design, section 7.7): a TCP client and a UDP
/// sender on this computer reach programs in the RISC-V Linux guest through port forwards.
/// Both rules listen on 127.0.0.1 only, so no firewall prompt comes up.
/// </summary>
/// <remarks>
/// The guest's servers are BusyBox programs in the image: <c>inetd</c> runs <c>cat</c> on TCP
/// port 7000 (an echo server), and <c>dnsd</c> answers name lookups on UDP port 5300 from a
/// one-line file. The host connects to its forward port, sends a line and reads it back; it
/// sends a name lookup for <c>retro.example</c> and reads the address from <c>dnsd</c>'s answer.
/// </remarks>
[TestFixture]
[NonParallelizable]
[Explicit("Boots Linux under OpenSBI: about a minute. Run by name: dotnet test --filter FullyQualifiedName~RiscVLinuxNatForwardTests")]
public class RiscVLinuxNatForwardTests
{
    private const int WaitSlices = 3000;

    [Test]
    public void Linux_OnTheNat_AHostTcpClientAndAHostUdpSender_ReachTheGuestThroughForwards()
    {
        string firmware = RiscV64LinuxMachine.FirmwarePath();
        string kernel = RiscV64LinuxMachine.KernelPath();
        Assert.That(File.Exists(firmware) && File.Exists(kernel), Is.True, "images missing: " + firmware + ", " + kernel);
        RiscV64LinuxMachine machine = new RiscV64LinuxMachine();
        NatEthernetBackend nat = new NatEthernetBackend(new NatAddressPlan(), true, null, false);
        machine.Ethernet.SetBackend(nat);
        machine.Ethernet.Start();
        int tcpPort = FreePort(SocketType.Stream);
        int udpPort = FreePort(SocketType.Dgram);
        Assert.That(nat.AddForward("tcp:127.0.0.1:" + tcpPort + ":7000", out string tcpRule), Is.True, tcpRule);
        Assert.That(nat.AddForward("udp 127.0.0.1 " + udpPort + " 5300", out string udpRule), Is.True, udpRule);
        try
        {
            StringBuilder text = new StringBuilder();
            machine.PrimaryConsole.OnByteOutput += b => text.Append((char)b);
            Assert.That(RunUntil(machine, text, "retrocore login: ", 6000), Is.True, Tail(text));
            text.Clear();
            Type(machine, "root\r");
            Assert.That(RunUntil(machine, text, "# ", 500), Is.True, "login:\n" + text);

            Command(machine, text, "ip link set eth0 up");
            Command(machine, text, "ip addr add 10.0.2.15/24 dev eth0");
            Command(machine, text, "ip route add default via 10.0.2.2");
            Command(machine, text, "echo '7000 stream tcp nowait root /bin/cat cat' > /etc/inetd.conf");
            Command(machine, text, "inetd /etc/inetd.conf");
            Command(machine, text, "echo 'retro.example 10.0.2.99' > /etc/dnsd.conf");
            Command(machine, text, "dnsd -c /etc/dnsd.conf -p 5300 -d");
            // One packet out, so the NAT knows the guest's address and MAC.
            Assert.That(Command(machine, text, "ping -c 1 10.0.2.2"), Does.Contain("1 packets received"));
            TestContext.Out.WriteLine(Command(machine, text, "netstat -ln | grep -E ':7000|:5300'"));

            // TCP: the host client's line comes back from cat in the guest.
            using TcpClient client = new TcpClient();
            client.Connect(IPAddress.Loopback, tcpPort);
            NetworkStream stream = client.GetStream();
            byte[] line = Encoding.ASCII.GetBytes("hello through the forward\n");
            stream.Write(line, 0, line.Length);
            StringBuilder echoed = new StringBuilder();
            byte[] buffer = new byte[256];
            for (int slice = 0; slice < WaitSlices && !echoed.ToString().Contains('\n'); slice++)
            {
                machine.Run(1_000_000);
                machine.Ethernet.Poll();
                while (stream.DataAvailable)
                {
                    int n = stream.Read(buffer, 0, buffer.Length);
                    echoed.Append(Encoding.ASCII.GetString(buffer, 0, n));
                }
            }
            TestContext.Out.WriteLine("tcp echo: " + echoed.ToString().Trim());
            Assert.That(echoed.ToString(), Is.EqualTo("hello through the forward\n"), "the guest's cat echoed the line");

            // UDP: dnsd in the guest answers the host's lookup.
            using Socket sender = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            sender.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            sender.SendTo(Query("retro.example"), new IPEndPoint(IPAddress.Loopback, udpPort));
            int got = 0;
            byte[] answer = new byte[512];
            EndPoint from = new IPEndPoint(IPAddress.Any, 0);
            for (int slice = 0; slice < WaitSlices && got == 0; slice++)
            {
                machine.Run(1_000_000);
                machine.Ethernet.Poll();
                if (sender.Poll(0, SelectMode.SelectRead))
                {
                    got = sender.ReceiveFrom(answer, ref from);
                }
            }
            Assert.That(got, Is.GreaterThan(12), "dnsd answered");
            Assert.That(((IPEndPoint)from).Port, Is.EqualTo(udpPort), "the answer comes from the forward's port");
            Assert.That(BinaryPrimitives.ReadUInt16BigEndian(answer.AsSpan(0)), Is.EqualTo(0x1234), "the same query id");
            Assert.That(BinaryPrimitives.ReadUInt16BigEndian(answer.AsSpan(6)), Is.EqualTo(1), "one answer");
            string address = answer[got - 4] + "." + answer[got - 3] + "." + answer[got - 2] + "." + answer[got - 1];
            TestContext.Out.WriteLine("udp lookup: retro.example -> " + address);
            Assert.That(address, Is.EqualTo("10.0.2.99"));

            string[] status = nat.DescribeStatus();
            for (int i = 0; i < status.Length; i++)
            {
                TestContext.Out.WriteLine(status[i]);
            }
            string[] forwards = nat.DescribeForwards();
            for (int i = 0; i < forwards.Length; i++)
            {
                TestContext.Out.WriteLine(forwards[i]);
            }
            Assert.That(nat.Router!.ForwardConnections, Is.EqualTo(1));
        }
        finally
        {
            machine.Ethernet.Stop();
        }
    }

    // RFC 1035 section 4.1: a standard query, id 0x1234, recursion desired, one question, class IN, type A.
    private static byte[] Query(string name)
    {
        string[] labels = name.Split('.');
        int length = 12 + 1 + 4;
        for (int i = 0; i < labels.Length; i++)
        {
            length += 1 + labels[i].Length;
        }
        byte[] q = new byte[length];
        BinaryPrimitives.WriteUInt16BigEndian(q.AsSpan(0), 0x1234);
        BinaryPrimitives.WriteUInt16BigEndian(q.AsSpan(2), 0x0100);
        BinaryPrimitives.WriteUInt16BigEndian(q.AsSpan(4), 1);
        int o = 12;
        for (int i = 0; i < labels.Length; i++)
        {
            q[o++] = (byte)labels[i].Length;
            Encoding.ASCII.GetBytes(labels[i]).CopyTo(q, o);
            o += labels[i].Length;
        }
        q[o++] = 0;
        BinaryPrimitives.WriteUInt16BigEndian(q.AsSpan(o), 1);
        BinaryPrimitives.WriteUInt16BigEndian(q.AsSpan(o + 2), 1);
        return q;
    }

    // A port nobody uses on 127.0.0.1 right now.
    private static int FreePort(SocketType type)
    {
        using Socket s = new Socket(AddressFamily.InterNetwork, type, type == SocketType.Stream ? ProtocolType.Tcp : ProtocolType.Udp);
        s.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)s.LocalEndPoint!).Port;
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
