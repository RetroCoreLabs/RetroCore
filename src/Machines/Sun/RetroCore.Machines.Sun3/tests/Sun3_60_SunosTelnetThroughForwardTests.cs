//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using RetroIO.Network.Ethernet;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using RetroIO.Network.Nat;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Phase 2 of the built-in NAT (host networking design, section 7.7, "done when"): a Sun-3/60
    /// on <c>--net=nat</c> boots SunOS 4.1.1 multi-user, and a TCP client on this computer
    /// telnets into it through the port forward <c>tcp:127.0.0.1:PORT:10.0.2.15:23</c>, sees
    /// <c>login:</c>, logs in as root and runs a command.
    /// </summary>
    /// <remarks>
    /// <para>The disk's own network address is not on the NAT's network, so the test logs in on
    /// the serial console first and moves <c>le0</c> to 10.0.2.15 with the gateway 10.0.2.2 as
    /// the default route. The forward listens on 127.0.0.1 only, so no firewall prompt comes up.
    /// The Ethernet manager is polled every 100 000 instructions, as a host engine polls between
    /// frames (one poll is the NAT's unit of emulated time).</para>
    /// <para>Everything ttya printed and everything the telnet client received is written to
    /// <c>Sun3_SunOS_TelnetForward.txt</c> next to the test binary.</para>
    /// </remarks>
    [TestFixture]
    [Category("SunOS")]
    [NonParallelizable]
    public sealed class Sun3_60_SunosTelnetThroughForwardTests
    {
        private static readonly string SunosImagePath = Path.Combine(
            TestContext.CurrentContext.TestDirectory,
            "..", "..", "..", "..", "test-fixtures", "HD0.sun360.sunos-4-1-1.img");

        private const long BootInstructions = 4_000_000_000L;

        private const long StepInstructions = 400_000_000L;

        private const int BatchSize = 4096;

        private const int PollEvery = 100_000;

        private long _sinceLastPoll;

        [Test]
        [Explicit("Needs the 1 GiB SunOS image; boots SunOS multi-user, several minutes. Run by name.")]
        public void Sun3_60_SunOS411_OnTheNat_AHostTelnetClientLogsInThroughAForward()
        {
            string imagePath = Path.GetFullPath(SunosImagePath);
            Assert.That(File.Exists(imagePath), Is.True, "SunOS 4.1.1 disk image not present at " + imagePath);

            EthernetBackends.Clear();
            NatEthernetBackend.RegisterFactory();
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            Assert.That(machine.TryApplyDisplayMode("serial-a"), Is.True);
            using Sun3TempDiskCopy disk = Sun3TempDiskCopy.Mount(machine, imagePath);
            machine.ConfigureFromArgs(new[] { "--net=nat" });
            IEthernetPortForwarding? forwards = machine.Ethernet.Backend as IEthernetPortForwarding;
            Assert.That(forwards, Is.Not.Null, "--net=nat attached the NAT");
            int port = FreePort();
            Assert.That(forwards!.AddForward("tcp:127.0.0.1:" + port + ":10.0.2.15:23", out string rule), Is.True, rule);
            machine.Reset();

            StringBuilder ttya = new StringBuilder(65536);
            machine.SccConsole.OnChannelATransmit += raw =>
            {
                byte b = (byte)(raw & 0x7F);
                if (b == (byte)'\r') return;
                if (b == (byte)'\n' || (b >= 0x20 && b < 0x7F)) ttya.Append((char)b);
            };
            StringBuilder telnet = new StringBuilder();
            string reportPath = Path.Combine(TestContext.CurrentContext.TestDirectory, "Sun3_SunOS_TelnetForward.txt");
            try
            {
                Assert.That(RunUntil(machine, ttya, "login:", BootInstructions), Is.True, "no login: on ttya");

                // The serial console: log in, put le0 on the NAT's network.
                TypeConsole(machine, "root\r");
                Assert.That(RunUntil(machine, ttya, "# ", StepInstructions), Is.True, "no shell prompt after root on ttya (a password?)");
                ConsoleCommand(machine, ttya, "ifconfig le0 10.0.2.15 netmask 255.255.255.0 up");
                ConsoleCommand(machine, ttya, "route add default 10.0.2.2 1");
                ConsoleCommand(machine, ttya, "ifconfig le0");

                // The host's telnet client through the forward.
                using TcpClient client = new TcpClient();
                client.Connect(IPAddress.Loopback, port);
                NetworkStream stream = client.GetStream();
                Assert.That(ReadUntil(machine, stream, telnet, "login:", StepInstructions), Is.True, "no login: over telnet");
                Send(stream, "root\r\n");
                Assert.That(ReadUntil(machine, stream, telnet, "# ", StepInstructions), Is.True, "no shell prompt over telnet");
                // The typed line comes back as an echo; only the shell's output holds "42".
                Send(stream, "echo telnet-`expr 40 + 2`-ok\r\n");
                Assert.That(ReadUntil(machine, stream, telnet, "telnet-42-ok", StepInstructions), Is.True, "the shell's output did not come back");

                NatEthernetBackend nat = (NatEthernetBackend)machine.Ethernet.Backend!;
                Assert.That(nat.Router!.ForwardConnections, Is.EqualTo(1));
                string[] status = nat.DescribeStatus();
                for (int i = 0; i < status.Length; i++)
                {
                    TestContext.Out.WriteLine(status[i]);
                }
            }
            finally
            {
                File.WriteAllText(reportPath, "---- ttya ----\n" + ttya + "\n---- telnet ----\n" + telnet);
                TestContext.Out.WriteLine("---- telnet ----\n" + telnet);
                TestContext.Out.WriteLine("report: " + reportPath);
                machine.Ethernet.Stop();
                EthernetBackends.Clear();
            }
        }

        private static int FreePort()
        {
            using Socket s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            s.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            return ((IPEndPoint)s.LocalEndPoint!).Port;
        }

        private void ConsoleCommand(Sun3Machine machine, StringBuilder ttya, string line)
        {
            ttya.Clear();
            TypeConsole(machine, line + "\r");
            Assert.That(RunUntil(machine, ttya, "# ", StepInstructions), Is.True, line + ": no prompt after it:\n" + ttya);
            TestContext.Out.WriteLine(ttya.ToString());
        }

        // One byte at a time: the SCC holds only a few received bytes, so each waits until
        // the guest has taken the one before.
        private void TypeConsole(Sun3Machine machine, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                long spent = 0;
                while (!machine.SccConsole.TryQueueReceiveData(channelA: true, (byte)text[i]))
                {
                    Step(machine);
                    spent += BatchSize;
                    Assert.That(spent, Is.LessThan(StepInstructions), "ttya never took byte " + i + " of " + text);
                }
                for (int j = 0; j < 50; j++)
                {
                    Step(machine);
                }
            }
        }

        private bool RunUntil(Sun3Machine machine, StringBuilder text, string expected, long budget)
        {
            for (long done = 0; done < budget; done += BatchSize)
            {
                Step(machine);
                if (machine.M68K.State.HaltedFlag != 0) return false;
                if ((done & 0xFFFFF) < BatchSize && text.ToString().Contains(expected, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        // Runs the machine while the telnet client reads. Telnet option requests (RFC 854:
        // IAC DO/WILL option) are refused (WONT/DONT), so the server falls back to the plain
        // network virtual terminal; the text is kept with bit 7 cleared.
        private bool ReadUntil(Sun3Machine machine, NetworkStream stream, StringBuilder text, string expected, long budget)
        {
            byte[] buffer = new byte[512];
            int iacState = 0;
            byte verb = 0;
            for (long done = 0; done < budget; done += BatchSize)
            {
                Step(machine);
                while (stream.DataAvailable)
                {
                    int n = stream.Read(buffer, 0, buffer.Length);
                    for (int i = 0; i < n; i++)
                    {
                        byte b = buffer[i];
                        if (iacState == 0)
                        {
                            if (b == 255) { iacState = 1; continue; }
                            byte c = (byte)(b & 0x7F);
                            if (c == (byte)'\n' || (c >= 0x20 && c < 0x7F)) text.Append((char)c);
                        }
                        else if (iacState == 1)
                        {
                            if (b >= 251 && b <= 254) { verb = b; iacState = 2; }
                            else iacState = 0;
                        }
                        else
                        {
                            // DO (253) -> WONT (252); WILL (251) -> DONT (254). A WONT or DONT
                            // agrees with what we already have, so it gets no answer (RFC 854).
                            if (verb == 253 || verb == 251)
                            {
                                byte answer = verb == 253 ? (byte)252 : (byte)254;
                                stream.Write(new byte[] { 255, answer, b }, 0, 3);
                            }
                            iacState = 0;
                        }
                    }
                }
                if (text.ToString().Contains(expected, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static void Send(NetworkStream stream, string line)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(line);
            stream.Write(bytes, 0, bytes.Length);
        }

        private void Step(Sun3Machine machine)
        {
            machine.Run(BatchSize);
            _sinceLastPoll += BatchSize;
            if (_sinceLastPoll >= PollEvery)
            {
                _sinceLastPoll = 0;
                machine.Ethernet.Poll();
            }
        }
    }
}
