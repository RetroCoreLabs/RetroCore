//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Transports.Tcp;
using NUnit.Framework;
using RetroCore.Devices.S370.Display3270;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// The machine on its one shared serial server (serial-port-shared-server-design.md, "3270
    /// terminals"): a 3270 in the device list is offered there by default, with its group; the
    /// own-port form keeps its own server; the 3215 console appears in the server's menu with the
    /// console-connection setting; a TN3270 client goes through the real server to the real device.
    /// Loopback, port 0.
    /// </summary>
    [TestFixture]
    public sealed class S370MachineSharedServerTests
    {
        private const byte Iac = 255;
        private const byte Will = 251;
        private const byte Wont = 252;
        private const byte Do = 253;
        private const byte Dont = 254;
        private const byte Sb = 250;
        private const byte Se = 240;
        private const byte Eor = 239;
        private const byte TerminalType = 24;

        private long _now;

        [Test]
        public void A_3270_with_only_its_address_is_on_the_shared_server_as_model_2()
        {
            using System370Machine m = new System370Machine();
            m.ConfigureFromArgs(new[] { "--device1=3270:0C0" });
            Assert.That(m.InstalledDevices[1].Service, Is.Null, "no listener of its own");
            Assert.That(m.InstalledDevices[1].Entry.ToString(), Is.EqualTo("3270:0C0"), "writes back as read");
            IReadOnlyList<IBlockTerminalEndpoint> blocks = m.CharacterDevices.BlockTerminals;
            Assert.That(blocks.Count, Is.EqualTo(1));
            Assert.That(blocks[0].Kind, Is.EqualTo("3270"));
            Assert.That(blocks[0].Address, Is.EqualTo("0C0"));
            Assert.That(blocks[0].Model, Is.EqualTo(2));
            Assert.That(blocks[0].Group, Is.EqualTo(string.Empty));
        }

        [Test]
        public void The_full_form_carries_a_group_and_a_dash_is_no_group()
        {
            using System370Machine m = new System370Machine();
            m.ConfigureFromArgs(new[] { "--device1=3270:0C0:shared:3:127.0.0.1:tso", "--device2=3270:0C1:shared:2:127.0.0.1:-" });
            IReadOnlyList<IBlockTerminalEndpoint> blocks = m.CharacterDevices.BlockTerminals;
            Assert.That(blocks.Count, Is.EqualTo(2));
            Assert.That(blocks[0].Group, Is.EqualTo("TSO"));
            Assert.That(blocks[0].Model, Is.EqualTo(3));
            Assert.That(blocks[1].Group, Is.EqualTo(string.Empty));
            Assert.That(m.InstalledDevices[1].Entry.ToString(), Is.EqualTo("3270:0C0:shared:3:127.0.0.1:tso"));
        }

        [TestCase("3270:0C0:shared", Description = "two values: cut short")]
        [TestCase("3270:0C0:shared:2", Description = "three values: cut short")]
        [TestCase("3270:0C0:telnet:2:127.0.0.1", Description = "connection neither shared nor a port")]
        [TestCase("3270:0C0:shared:2:127.0.0.1:TOOLONGNAME", Description = "group longer than 8")]
        [TestCase("3270:0C0:shared:2:127.0.0.1:A-B", Description = "group not letters and digits")]
        public void A_bad_shared_entry_is_refused(string text)
        {
            Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse(text, S370DeviceRegistry.CreateStandard()));
        }

        [Test]
        public void The_own_port_form_keeps_its_own_server_and_is_not_on_the_shared_server()
        {
            using System370Machine m = new System370Machine();
            m.ConfigureFromArgs(new[] { "--device1=3270:0C0:0:2:127.0.0.1" });
            Assert.That(m.InstalledDevices[1].Service, Is.InstanceOf<Tn3270Service>());
            Assert.That(m.InstalledDevices[1].BlockTerminal, Is.Null);
            Assert.That(m.CharacterDevices.BlockTerminals.Count, Is.EqualTo(0));
        }

        [Test]
        public void A_new_device_list_takes_the_old_3270s_off_the_shared_server()
        {
            using System370Machine m = new System370Machine();
            m.ConfigureFromArgs(new[] { "--device1=3270:0C0" });
            Assert.That(m.CharacterDevices.BlockTerminals.Count, Is.EqualTo(1));
            m.ConfigureFromArgs(new[] { "--device1=none" });
            Assert.That(m.CharacterDevices.BlockTerminals.Count, Is.EqualTo(0));
        }

        [Test]
        public void The_3215_console_is_in_the_shared_server_menu_with_console_connection_shared()
        {
            using System370Machine m = new System370Machine();
            m.InitializeActivity();   // what a host does: the consoles become the machine's character devices
            Assert.That(m.CharacterDevices.IsShared("3215-009"), Is.False, "a terminal at first");
            m.ConfigureFromArgs(new[] { "--console-connection=shared" });
            Assert.That(m.CharacterDevices.IsShared("3215-009"), Is.True);

            TelnetPortSelectorServer server = new TelnetPortSelectorServer(m.CharacterDevices, 0);
            Assert.That(server.Start(), Is.True);
            try
            {
                Assert.That(server.Is3270ModeOn, Is.False, "no 3270 in the list: nothing is asked");
                using TcpClient client = new TcpClient("127.0.0.1", server.Port);
                string menu = DrainFor(client.GetStream(), 600);
                Assert.That(menu, Does.Contain("3215-009"), "the console is offered by the shared server");
                Assert.That(menu, Does.Contain("free"));
            }
            finally { server.Stop(); }

            m.ConfigureFromArgs(new[] { "--console-connection=terminal" });
            Assert.That(m.CharacterDevices.IsShared("3215-009"), Is.False, "terminal takes it off again");
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--console-connection=printer" }));
        }

        [Test]
        public void A_tn3270_client_reaches_the_machines_3270_through_the_shared_server_and_leaving_frees_it()
        {
            using System370Machine m = new System370Machine();
            m.ConfigureFromArgs(new[] { "--device1=3270:0C0" });
            Ibm3270Display display = (Ibm3270Display)m.InstalledDevices[1].Device;
            IBlockTerminalEndpoint endpoint = m.CharacterDevices.BlockTerminals[0];

            TelnetPortSelectorServer server = new TelnetPortSelectorServer(m.CharacterDevices, 0);
            Assert.That(server.Start(), Is.True);
            try
            {
                Assert.That(server.Is3270ModeOn, Is.True, "a shared 3270 turns 3270 mode on with no extra setting");
                TcpClient client = new TcpClient("127.0.0.1", server.Port);
                NetworkStream s = client.GetStream();
                NegotiateAsTn3270Client(s, "IBM-3278-2");
                Assert.That(SpinUntil(() => endpoint.IsBusy, 2000), Is.True);

                // The device takes the station on the machine thread (its scheduler tick) and sends
                // its whole screen: a record ending in IAC EOR reaches the client.
                // The client's last answers (BINARY) cross the socket on the server's thread; keep
                // ticking the device as the machine thread would until it has its station.
                Assert.That(SpinUntil(() => { Pump(display); return display.StationAttached; }, 2000), Is.True);
                Assert.That(ReadUntilEor(s), Is.True, "the screen reached the client");

                client.Close();
                Assert.That(SpinUntil(() => !endpoint.IsBusy, 2000), Is.True, "leaving frees the 3270");
                Pump(display);
                Assert.That(display.StationAttached, Is.False);
            }
            finally { server.Stop(); }
        }

        /// <summary>
        /// A TN3270 client that names a display of the switched 3274 of a 3705 in the NCP
        /// high-level emulation mode (its address and the LU's local address, such as 660-02)
        /// reaches it through the shared server: the display's power goes on and its screen goes
        /// to the client.
        /// </summary>
        [Test]
        public void A_tn3270_client_reaches_a_display_of_the_ncp_high_level_emulation_through_the_shared_server()
        {
            using System370Machine m = new System370Machine();
            m.ConfigureFromArgs(new[] { "--device1=3705:660:II:128:*:*:ncp-hle:N07:N08:7:8:00017:2" });
            RetroCore.Devices.S370.Comm3705.NcpHle.NcpHleController hle = (RetroCore.Devices.S370.Comm3705.NcpHle.NcpHleController)m.InstalledDevices[1].Device;
            Assert.That(m.CharacterDevices.BlockTerminals.Count, Is.EqualTo(2), "two displays");
            TelnetPortSelectorServer server = new TelnetPortSelectorServer(m.CharacterDevices, 0);
            Assert.That(server.Start(), Is.True);
            try
            {
                TcpClient client = new TcpClient("127.0.0.1", server.Port);
                NetworkStream s = client.GetStream();
                NegotiateAsTn3270Client(s, "IBM-3278-2@NCP660");
                Assert.That(SpinUntil(() =>
                {
                    _now += RetroCore.Devices.S370.Comm3705.NcpHle.NcpHleController.PollNanoseconds;
                    hle.Clock(new SchedulerTick(_now, 0));
                    return hle.Network.Cluster.Units[0].PowerOn;
                }, 2000), Is.True, "the display of LU 2 is switched on");
                Assert.That(ReadUntilEor(s), Is.True, "its screen reached the client");
                client.Close();
            }
            finally { server.Stop(); }
        }

        // Plays the client side of RFC 1576 section 4 until the server stops asking.
        private static void NegotiateAsTn3270Client(NetworkStream s, string type)
        {
            s.ReadTimeout = 3000;
            byte[] buf = new byte[256];
            int quiet = 0;
            while (quiet < 3)
            {
                int n;
                try { n = s.Read(buf, 0, buf.Length); }
                catch (System.IO.IOException) { quiet++; continue; }
                if (n <= 0) return;
                List<byte> reply = new List<byte>();
                for (int i = 0; i < n; i++)
                {
                    if (buf[i] != Iac || i + 2 >= n + 1) continue;
                    byte verb = buf[i + 1];
                    if (verb == Sb)
                    {
                        reply.Add(Iac); reply.Add(Sb); reply.Add(TerminalType); reply.Add(0);
                        reply.AddRange(Encoding.ASCII.GetBytes(type));
                        reply.Add(Iac); reply.Add(Se);
                        i += 5;
                        continue;
                    }
                    if (verb == Do || verb == Will || verb == Dont || verb == Wont)
                    {
                        reply.Add(Iac);
                        reply.Add(verb == Do ? Will : verb == Will ? Do : verb == Dont ? Wont : Dont);
                        reply.Add(buf[i + 2]);
                        i += 2;
                    }
                }
                if (reply.Count > 0) s.Write(reply.ToArray());
                if (reply.Count > 0 && ContainsBinary(reply)) return;   // last round: agreed to BINARY
            }
        }

        private static bool ContainsBinary(List<byte> reply)
        {
            for (int i = 0; i + 2 < reply.Count; i++)
            {
                if (reply[i] == Iac && (reply[i + 1] == Will || reply[i + 1] == Do) && reply[i + 2] == 0) return true;
            }
            return false;
        }

        private static bool ReadUntilEor(NetworkStream s)
        {
            s.ReadTimeout = 3000;
            byte[] buf = new byte[4096];
            byte last = 0;
            while (true)
            {
                int n;
                try { n = s.Read(buf, 0, buf.Length); }
                catch (System.IO.IOException) { return false; }
                if (n <= 0) return false;
                for (int i = 0; i < n; i++)
                {
                    if (last == Iac && buf[i] == Eor) return true;
                    last = buf[i];
                }
            }
        }

        private void Pump(Ibm3270Display display)
        {
            for (int i = 0; i < 4; i++)
            {
                _now += 1000;
                display.Clock(new SchedulerTick(_now, 0));
            }
        }

        private static string DrainFor(NetworkStream s, int ms)
        {
            s.ReadTimeout = 60;
            StringBuilder sb = new StringBuilder();
            byte[] buf = new byte[512];
            int waited = 0;
            while (waited < ms)
            {
                try
                {
                    int n = s.Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    for (int i = 0; i < n; i++) if (buf[i] >= 0x20 && buf[i] < 0x7F) sb.Append((char)buf[i]);
                }
                catch (System.IO.IOException) { waited += 60; }
            }
            return sb.ToString();
        }

        private static bool SpinUntil(Func<bool> cond, int timeoutMs)
        {
            int waited = 0;
            while (!cond() && waited < timeoutMs) { Thread.Sleep(10); waited += 10; }
            return cond();
        }
    }
}
