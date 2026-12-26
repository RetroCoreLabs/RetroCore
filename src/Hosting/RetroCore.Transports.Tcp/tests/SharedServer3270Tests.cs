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
using NUnit.Framework;

namespace RetroCore.Transports.Tcp.Tests
{
    /// <summary>
    /// 3270 terminals on the shared serial server's telnet side (serial-port-shared-server-design.md,
    /// "3270 terminals"), over loopback on port 0: a client naming a 3270 terminal type is given a
    /// display station (first free, by address, by group), a third with none free is refused, a
    /// plain telnet client still gets the serial port menu, and a client leaving frees its station.
    /// The display stations are stand-ins that write which station a client got.
    /// </summary>
    [TestFixture]
    public sealed class SharedServer3270Tests
    {
        private const byte Iac = 255;
        private const byte Will = 251;
        private const byte Wont = 252;
        private const byte Do = 253;
        private const byte Sb = 250;
        private const byte Se = 240;
        private const byte TerminalType = 24;

        [Test]
        public void First_client_gets_the_first_free_3270_the_second_the_next_and_a_third_is_refused()
        {
            FakeBlockRegistry reg = new FakeBlockRegistry();
            reg.Blocks.Add(new FakeStation("0C0", 2, string.Empty));
            reg.Blocks.Add(new FakeStation("0C1", 2, string.Empty));
            TelnetPortSelectorServer server = Start(reg);
            try
            {
                using TcpClient c1 = Tn3270Client(server.Port, "IBM-3278-2", out string got1);
                Assert.That(got1, Is.EqualTo("STATION 0C0"));
                using TcpClient c2 = Tn3270Client(server.Port, "IBM-3278-2", out string got2);
                Assert.That(got2, Is.EqualTo("STATION 0C1"));
                using TcpClient c3 = Tn3270Client(server.Port, "IBM-3278-2", out string got3);
                Assert.That(got3, Is.EqualTo("MESSAGE " + SharedSerialServerOptions.DefaultBusy3270Text), "none free: the busy text on the client's screen");
                Assert.That(ReadsEndOfStream(c3), Is.True, "and the client is disconnected");
            }
            finally { server.Stop(); }
        }

        [Test]
        public void At_address_gives_that_station()
        {
            FakeBlockRegistry reg = new FakeBlockRegistry();
            reg.Blocks.Add(new FakeStation("0C0", 2, string.Empty));
            reg.Blocks.Add(new FakeStation("0C1", 2, string.Empty));
            TelnetPortSelectorServer server = Start(reg);
            try
            {
                using TcpClient c1 = Tn3270Client(server.Port, "IBM-3278-2@0C1", out string got1);
                Assert.That(got1, Is.EqualTo("STATION 0C1"));
                Assert.That(reg.Blocks[1].LastRequest!.Selector, Is.EqualTo("0C1"));
                Assert.That(reg.Blocks[1].LastRequest!.BaseType, Is.EqualTo("IBM-3278-2"));

                // The same station again: busy, with the reason, not another station.
                using TcpClient c2 = Tn3270Client(server.Port, "IBM-3278-2@0C1", out string got2);
                Assert.That(got2, Does.StartWith("MESSAGE Display station 0C1 is busy"));
            }
            finally { server.Stop(); }
        }

        [Test]
        public void At_group_gives_a_station_of_that_group_and_grouped_stations_are_kept_for_it()
        {
            FakeBlockRegistry reg = new FakeBlockRegistry();
            reg.Blocks.Add(new FakeStation("0C0", 2, string.Empty));
            reg.Blocks.Add(new FakeStation("0C1", 2, "TSO"));
            reg.Blocks.Add(new FakeStation("0C2", 2, "TSO"));
            TelnetPortSelectorServer server = Start(reg);
            try
            {
                using TcpClient c1 = Tn3270Client(server.Port, "IBM-3278-2@tso", out string got1);
                Assert.That(got1, Is.EqualTo("STATION 0C1"), "first free of the group, any case");
                using TcpClient c2 = Tn3270Client(server.Port, "IBM-3278-2", out string got2);
                Assert.That(got2, Is.EqualTo("STATION 0C0"), "no group named: a station in no group");
                using TcpClient c3 = Tn3270Client(server.Port, "IBM-3278-2", out string got3);
                Assert.That(got3, Does.StartWith("MESSAGE "), "0C2 is free but kept for group TSO");
                using TcpClient c4 = Tn3270Client(server.Port, "IBM-3278-2@NOSUCH", out string got4);
                Assert.That(got4, Does.Contain("no display station's address and no group's name"));
            }
            finally { server.Stop(); }
        }

        [Test]
        public void Grouped_to_any_lets_a_client_naming_no_group_take_a_grouped_station()
        {
            FakeBlockRegistry reg = new FakeBlockRegistry();
            reg.Blocks.Add(new FakeStation("0C1", 2, "TSO"));
            SharedSerialServerOptions options = new SharedSerialServerOptions { Grouped3270ToAnyClient = true };
            TelnetPortSelectorServer server = Start(reg, options);
            try
            {
                using TcpClient c1 = Tn3270Client(server.Port, "IBM-3278-2", out string got1);
                Assert.That(got1, Is.EqualTo("STATION 0C1"));
            }
            finally { server.Stop(); }
        }

        [Test]
        public void Named_only_refuses_a_client_that_names_no_station()
        {
            FakeBlockRegistry reg = new FakeBlockRegistry();
            reg.Blocks.Add(new FakeStation("0C0", 2, string.Empty));
            SharedSerialServerOptions options = new SharedSerialServerOptions { Assign3270 = SharedServer3270Assign.NamedOnly };
            TelnetPortSelectorServer server = Start(reg, options);
            try
            {
                using TcpClient c1 = Tn3270Client(server.Port, "IBM-3278-2", out string got1);
                Assert.That(got1, Does.StartWith("MESSAGE This server gives display stations by name only"));
                using TcpClient c2 = Tn3270Client(server.Port, "IBM-3278-2@0C0", out string got2);
                Assert.That(got2, Is.EqualTo("STATION 0C0"));
            }
            finally { server.Stop(); }
        }

        [Test]
        public void A_client_of_another_model_is_not_given_a_model_2_station()
        {
            FakeBlockRegistry reg = new FakeBlockRegistry();
            reg.Blocks.Add(new FakeStation("0C0", 2, string.Empty));
            TelnetPortSelectorServer server = Start(reg);
            try
            {
                using TcpClient c1 = Tn3270Client(server.Port, "IBM-3278-4", out string got1);
                Assert.That(got1, Does.StartWith("MESSAGE No free display station is a model 4; a free one is a model 2"), "free, so not 'busy'");
                using TcpClient c2 = Tn3270Client(server.Port, "IBM-3278-4@0C0", out string got2);
                Assert.That(got2, Does.Contain("is a model 2"));
                Assert.That(reg.Blocks[0].IsBusy, Is.False);
            }
            finally { server.Stop(); }
        }

        [Test]
        public void A_station_that_takes_any_model_is_given_to_a_client_of_another_model()
        {
            // A local 3270 on the reference mainframe emulator takes any client and runs at its model.
            FakeBlockRegistry reg = new FakeBlockRegistry();
            reg.Blocks.Add(new FakeStation("0C0", 2, string.Empty) { TakesAnyModel = true });
            reg.Blocks.Add(new FakeStation("0C1", 2, string.Empty) { TakesAnyModel = true });
            TelnetPortSelectorServer server = Start(reg);
            try
            {
                using TcpClient c1 = Tn3270Client(server.Port, "IBM-3278-4", out string got1);
                Assert.That(got1, Is.EqualTo("STATION 0C0"));
                Assert.That(reg.Blocks[0].LastRequest!.Model, Is.EqualTo(4), "the station is told the client's model");
                using TcpClient c2 = Tn3270Client(server.Port, "IBM-3278-3@0C1", out string got2);
                Assert.That(got2, Is.EqualTo("STATION 0C1"));
            }
            finally { server.Stop(); }
        }

        [Test]
        public void Extended_types_can_be_switched_off()
        {
            FakeBlockRegistry reg = new FakeBlockRegistry();
            reg.Blocks.Add(new FakeStation("0C0", 2, string.Empty));
            TelnetPortSelectorServer server = Start(reg);
            try
            {
                using TcpClient c1 = Tn3270Client(server.Port, "IBM-3279-2-E", out string got1);
                Assert.That(got1, Is.EqualTo("STATION 0C0"), "-E taken by default");
                Assert.That(reg.Blocks[0].LastRequest!.Extended, Is.True);
            }
            finally { server.Stop(); }

            FakeBlockRegistry reg2 = new FakeBlockRegistry();
            reg2.Blocks.Add(new FakeStation("0C0", 2, string.Empty));
            TelnetPortSelectorServer server2 = Start(reg2, new SharedSerialServerOptions { Accept3270Extended = false });
            try
            {
                using TcpClient c1 = Tn3270Client(server2.Port, "IBM-3279-2-E", out string got1);
                Assert.That(got1, Does.Contain("switched off"));
            }
            finally { server2.Stop(); }
        }

        [Test]
        public void The_station_is_given_the_bytes_already_exchanged()
        {
            FakeBlockRegistry reg = new FakeBlockRegistry();
            reg.Blocks.Add(new FakeStation("0C0", 2, string.Empty));
            TelnetPortSelectorServer server = Start(reg);
            try
            {
                using TcpClient c1 = Tn3270Client(server.Port, "IBM-3278-2", out _);
                BlockTerminalRequest r = reg.Blocks[0].LastRequest!;
                Assert.That(r.SentToClient.ToArray(), Is.EqualTo(new byte[] { Iac, Do, TerminalType, Iac, Sb, TerminalType, 1, Iac, Se }),
                    "DO TERMINAL-TYPE then SB SEND: the first two steps of RFC 1576 section 4");
                Assert.That(Encoding.ASCII.GetString(r.ReceivedFromClient.ToArray()), Does.Contain("IBM-3278-2"));
                Assert.That(r.Model, Is.EqualTo(2));

                // Bytes the client sends after the station took it reach the station's session.
                c1.GetStream().Write(new byte[] { 0x7D, 0x40, Iac, 239 });
                Assert.That(SpinUntil(() => reg.Blocks[0].Fed >= 4, 2000), Is.True);
            }
            finally { server.Stop(); }
        }

        [Test]
        public void Disconnect_frees_the_3270_for_the_next_client()
        {
            FakeBlockRegistry reg = new FakeBlockRegistry();
            reg.Blocks.Add(new FakeStation("0C0", 2, string.Empty));
            TelnetPortSelectorServer server = Start(reg);
            try
            {
                TcpClient c1 = Tn3270Client(server.Port, "IBM-3278-2", out string got1);
                Assert.That(got1, Is.EqualTo("STATION 0C0"));
                Assert.That(reg.Blocks[0].IsBusy, Is.True);
                c1.Close();
                Assert.That(SpinUntil(() => !reg.Blocks[0].IsBusy, 2000), Is.True, "leaving frees the station");

                using TcpClient c2 = Tn3270Client(server.Port, "IBM-3278-2", out string got2);
                Assert.That(got2, Is.EqualTo("STATION 0C0"));
            }
            finally { server.Stop(); }
        }

        [Test]
        public void A_plain_telnet_client_still_gets_the_menu_whatever_it_answers()
        {
            FakeBlockRegistry reg = new FakeBlockRegistry();
            reg.Chars.Add(new FakeMachineConsole("serial0"));
            reg.Blocks.Add(new FakeStation("0C0", 2, string.Empty));
            TelnetPortSelectorServer server = Start(reg);
            try
            {
                Assert.That(server.Is3270ModeOn, Is.True, "auto: on, because a 3270 is offered");

                // 1. Refuses to say its terminal type.
                using TcpClient a = new TcpClient("127.0.0.1", server.Port);
                NetworkStream sa = a.GetStream();
                Assert.That(ReadExactly(sa, 3), Is.EqualTo(new byte[] { Iac, Do, TerminalType }));
                sa.Write(new byte[] { Iac, Wont, TerminalType });
                string menuA = DrainFor(sa, 600);
                Assert.That(menuA, Does.Contain(SharedSerialServerOptions.DefaultBanner));
                Assert.That(menuA, Does.Contain("serial0"));

                // 2. Says it is an xterm.
                using TcpClient b = new TcpClient("127.0.0.1", server.Port);
                NetworkStream sb = b.GetStream();
                Assert.That(ReadExactly(sb, 3), Is.EqualTo(new byte[] { Iac, Do, TerminalType }));
                sb.Write(new byte[] { Iac, Will, TerminalType });
                Assert.That(ReadExactly(sb, 6), Is.EqualTo(new byte[] { Iac, Sb, TerminalType, 1, Iac, Se }));
                SendType(sb, "XTERM");
                string menuB = DrainFor(sb, 600);
                Assert.That(menuB, Does.Contain(SharedSerialServerOptions.DefaultBanner));

                // ...and picks the port as usual: the menu still works after the question.
                WriteAscii(sb, "1\r");
                Assert.That(SpinUntil(() => reg.IsBusy("serial0"), 2000), Is.True);
                Assert.That(reg.Blocks[0].IsBusy, Is.False, "a plain client never takes a 3270");
            }
            finally { server.Stop(); }
        }

        [Test]
        public void A_client_that_never_answers_gets_the_menu_after_the_wait()
        {
            FakeBlockRegistry reg = new FakeBlockRegistry();
            reg.Chars.Add(new FakeMachineConsole("serial0"));
            reg.Blocks.Add(new FakeStation("0C0", 2, string.Empty));
            TelnetPortSelectorServer server = Start(reg, new SharedSerialServerOptions { TerminalTypeWaitMilliseconds = 300 });
            try
            {
                using TcpClient a = new TcpClient("127.0.0.1", server.Port);
                string menu = DrainFor(a.GetStream(), 1500);
                Assert.That(menu, Does.Contain(SharedSerialServerOptions.DefaultBanner));
            }
            finally { server.Stop(); }
        }

        [Test]
        public void With_3270_mode_off_nothing_is_asked()
        {
            FakeBlockRegistry reg = new FakeBlockRegistry();
            reg.Chars.Add(new FakeMachineConsole("serial0"));
            reg.Blocks.Add(new FakeStation("0C0", 2, string.Empty));
            TelnetPortSelectorServer server = Start(reg, new SharedSerialServerOptions { Block3270Mode = SharedServer3270Mode.Off });
            try
            {
                Assert.That(server.Is3270ModeOn, Is.False);
                using TcpClient a = new TcpClient("127.0.0.1", server.Port);
                NetworkStream s = a.GetStream();
                Assert.That(ReadExactly(s, 3), Is.EqualTo(new byte[] { Iac, Will, 1 }), "the old greeting first: IAC WILL ECHO");
            }
            finally { server.Stop(); }
        }

        [Test]
        public void Auto_is_off_without_a_3270_and_on_without_one_is_on()
        {
            FakeBlockRegistry reg = new FakeBlockRegistry();
            TelnetPortSelectorServer auto = new TelnetPortSelectorServer(reg, 0, new SharedSerialServerOptions());
            Assert.That(auto.Is3270ModeOn, Is.False);
            TelnetPortSelectorServer on = new TelnetPortSelectorServer(reg, 0, new SharedSerialServerOptions { Block3270Mode = SharedServer3270Mode.On });
            Assert.That(on.Is3270ModeOn, Is.True);
            TelnetPortSelectorServer plain = new TelnetPortSelectorServer(new FakeCharacterDeviceRegistry(), 0, new SharedSerialServerOptions());
            Assert.That(plain.Is3270ModeOn, Is.False, "a registry with no block terminals at all");
        }

        [Test]
        public void The_3270_settings_read_write_and_reset()
        {
            SharedSerialServerOptions o = new SharedSerialServerOptions();
            Assert.That(o.Setting3270Lines(), Is.Empty, "defaults write no lines");
            Assert.That(o.TryApply3270Setting("console.mux.3270", "off", out _), Is.True);
            Assert.That(o.TryApply3270Setting("console.mux.3270.extended", "off", out _), Is.True);
            Assert.That(o.TryApply3270Setting("console.mux.3270.wait", "500", out _), Is.True);
            Assert.That(o.TryApply3270Setting("console.mux.3270.model", "4", out _), Is.True);
            Assert.That(o.TryApply3270Setting("console.mux.3270.assign", "named", out _), Is.True);
            Assert.That(o.TryApply3270Setting("console.mux.3270.grouped-to-any", "on", out _), Is.True);
            Assert.That(o.TryApply3270Setting("console.mux.3270.busy-text", "Come back later", out _), Is.True);
            List<string> lines = o.Setting3270Lines();
            Assert.That(lines, Is.EqualTo(new[]
            {
                "console.mux.3270 off", "console.mux.3270.extended off", "console.mux.3270.wait 500", "console.mux.3270.model 4",
                "console.mux.3270.assign named", "console.mux.3270.grouped-to-any on", "console.mux.3270.busy-text Come back later",
            }));

            // Read back the same.
            SharedSerialServerOptions o2 = new SharedSerialServerOptions();
            for (int i = 0; i < lines.Count; i++)
            {
                int space = lines[i].IndexOf(' ');
                Assert.That(o2.TryApply3270Setting(lines[i].Substring(0, space), lines[i].Substring(space + 1), out _), Is.True, lines[i]);
            }
            Assert.That(o2.Setting3270Lines(), Is.EqualTo(lines));

            o.ResetToDefaults();
            Assert.That(o.Setting3270Lines(), Is.Empty);

            Assert.That(o.TryApply3270Setting("console.mux.3270", "maybe", out string? e1), Is.False);
            Assert.That(e1, Does.Contain("auto, on or off"));
            Assert.That(o.TryApply3270Setting("console.mux.3270.model", "6", out _), Is.False);
            Assert.That(o.TryApply3270Setting("console.mux.3270.wait", "5", out _), Is.False);
            Assert.That(o.TryApply3270Setting("console.mux.3270.assign", "random", out _), Is.False);
            Assert.That(o.TryApply3270Setting("console.mux.key", "ctrl-b", out string? e2), Is.False, "not a 3270 line");
            Assert.That(e2, Is.Null);
            Assert.That(SharedSerialServerOptions.Help3270().Length, Is.EqualTo(7), "a help line for every setting");
        }

        [Test]
        public void A_printer_client_gets_a_3287_and_a_display_client_never_does()
        {
            FakeBlockRegistry reg = new FakeBlockRegistry();
            reg.Blocks.Add(new FakeStation("0C0", 2, string.Empty));
            reg.Blocks.Add(new FakeStation("0C7", 1, string.Empty, "3287"));
            TelnetPortSelectorServer server = Start(reg);
            try
            {
                using TcpClient p1 = Tn3270Client(server.Port, "IBM-3287-1", out string gotP1);
                Assert.That(gotP1, Is.EqualTo("STATION 0C7"), "IBM-3287-1 goes to the endpoint of kind 3287");
                Assert.That(reg.Blocks[1].LastRequest!.Model, Is.EqualTo(1));
                using TcpClient d1 = Tn3270Client(server.Port, "IBM-3278-2", out string gotD1);
                Assert.That(gotD1, Is.EqualTo("STATION 0C0"), "a display client is never given the printer");

                // A second printer client: no 3287 free, and a printer has no screen for a message.
                using TcpClient p2 = Tn3270Client(server.Port, "IBM-3287-1", out string gotP2);
                Assert.That(gotP2, Is.Empty);
                Assert.That(ReadsEndOfStream(p2), Is.True, "closed without a message");
            }
            finally { server.Stop(); }
        }

        [Test]
        public void A_printer_client_naming_a_display_station_or_a_group_is_routed_by_kind()
        {
            FakeBlockRegistry reg = new FakeBlockRegistry();
            reg.Blocks.Add(new FakeStation("0C0", 2, string.Empty));
            reg.Blocks.Add(new FakeStation("0C7", 1, "PRT", "3287"));
            TelnetPortSelectorServer server = Start(reg);
            try
            {
                using TcpClient p1 = Tn3270Client(server.Port, "IBM-3287-1@0C0", out string got1);
                Assert.That(got1, Is.Empty, "0C0 is a display station: the printer client is closed");
                Assert.That(reg.Blocks[0].IsBusy, Is.False);

                using TcpClient p2 = Tn3270Client(server.Port, "IBM-3287-1", out string got2);
                Assert.That(got2, Is.Empty, "the only 3287 is in group PRT and the client named no group");

                using TcpClient p3 = Tn3270Client(server.Port, "IBM-3287-1@prt", out string got3);
                Assert.That(got3, Is.EqualTo("STATION 0C7"));
            }
            finally { server.Stop(); }
        }

        [Test]
        public void Auto_is_on_with_only_a_3287_printer_offered()
        {
            FakeBlockRegistry reg = new FakeBlockRegistry();
            reg.Blocks.Add(new FakeStation("0C7", 1, string.Empty, "3287"));
            TelnetPortSelectorServer auto = new TelnetPortSelectorServer(reg, 0, new SharedSerialServerOptions());
            Assert.That(auto.Is3270ModeOn, Is.True);
        }

        [TestCase("IBM-3287-1", true, 1, "3287", "")]
        [TestCase("ibm-3287-1@prt", true, 1, "3287", "PRT")]
        [TestCase("IBM-3287-2", false, 0, "3287", "")]
        [TestCase("IBM-3287", false, 0, "3287", "")]
        [TestCase("IBM-3278-2", true, 2, "3270", "")]
        public void Printer_terminal_types_are_read(string type, bool valid, int model, string kind, string selector)
        {
            Tn3270TerminalType t = Tn3270TerminalType.Parse(type, 2);
            Assert.That(t.Is3270, Is.True);
            Assert.That(t.Valid, Is.EqualTo(valid));
            Assert.That(t.Kind, Is.EqualTo(kind));
            if (!valid) return;
            Assert.That(t.Model, Is.EqualTo(model));
            Assert.That(t.Selector, Is.EqualTo(selector));
        }

        [TestCase("IBM-3278-2", true, true, 2, false, "")]
        [TestCase("ibm-3279-5-e@tso", true, true, 5, true, "TSO")]
        [TestCase("IBM-3278", true, true, 3, false, "")]
        [TestCase("IBM-3278-9", true, false, 0, false, "")]
        [TestCase("IBM-3278-2@", true, false, 0, false, "")]
        [TestCase("XTERM", false, false, 0, false, "")]
        public void Terminal_types_are_read(string type, bool is3270, bool valid, int model, bool extended, string selector)
        {
            Tn3270TerminalType t = Tn3270TerminalType.Parse(type, 3);
            Assert.That(t.Is3270, Is.EqualTo(is3270));
            Assert.That(t.Valid, Is.EqualTo(valid));
            if (!valid) return;
            Assert.That(t.Model, Is.EqualTo(model));
            Assert.That(t.Extended, Is.EqualTo(extended));
            Assert.That(t.Selector, Is.EqualTo(selector));
        }

        // ── helpers ──────────────────────────────────────────────────────────

        private static TelnetPortSelectorServer Start(FakeBlockRegistry reg, SharedSerialServerOptions? options = null)
        {
            TelnetPortSelectorServer server = new TelnetPortSelectorServer(reg, 0, options ?? new SharedSerialServerOptions());
            Assert.That(server.Start(), Is.True);
            return server;
        }

        /// <summary>A TN3270 client stand-in: answers the terminal-type question, then reads the station's first line.</summary>
        private static TcpClient Tn3270Client(int port, string type, out string firstLine)
        {
            TcpClient client = new TcpClient("127.0.0.1", port);
            NetworkStream s = client.GetStream();
            Assert.That(ReadExactly(s, 3), Is.EqualTo(new byte[] { Iac, Do, TerminalType }), "asked: DO TERMINAL-TYPE");
            s.Write(new byte[] { Iac, Will, TerminalType });
            Assert.That(ReadExactly(s, 6), Is.EqualTo(new byte[] { Iac, Sb, TerminalType, 1, Iac, Se }), "asked: SB TERMINAL-TYPE SEND");
            SendType(s, type);
            firstLine = ReadLine(s);
            return client;
        }

        private static void SendType(NetworkStream s, string type)
        {
            List<byte> b = new List<byte> { Iac, Sb, TerminalType, 0 };
            b.AddRange(Encoding.ASCII.GetBytes(type));
            b.Add(Iac);
            b.Add(Se);
            s.Write(b.ToArray());
        }

        private static byte[] ReadExactly(NetworkStream s, int count)
        {
            s.ReadTimeout = 3000;
            byte[] buffer = new byte[count];
            int got = 0;
            while (got < count)
            {
                int n = s.Read(buffer, got, count - got);
                if (n <= 0) break;
                got += n;
            }
            return got == count ? buffer : buffer.AsSpan(0, got).ToArray();
        }

        private static string ReadLine(NetworkStream s)
        {
            s.ReadTimeout = 3000;
            StringBuilder sb = new StringBuilder();
            byte[] one = new byte[1];
            while (true)
            {
                int n;
                try { n = s.Read(one, 0, 1); }
                catch (System.IO.IOException) { break; }
                if (n <= 0 || one[0] == (byte)'\n') break;
                if (one[0] != (byte)'\r') sb.Append((char)one[0]);
            }
            return sb.ToString();
        }

        private static bool ReadsEndOfStream(TcpClient c)
        {
            NetworkStream s = c.GetStream();
            s.ReadTimeout = 3000;
            byte[] b = new byte[16];
            try { return s.Read(b, 0, b.Length) <= 0; }
            catch (System.IO.IOException) { return true; }   // reset by the server: also ended
        }

        private static void WriteAscii(NetworkStream s, string text)
        {
            byte[] b = Encoding.ASCII.GetBytes(text);
            s.Write(b, 0, b.Length);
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

        /// <summary>A registry with character ports and block terminals.</summary>
        private sealed class FakeBlockRegistry : ICharacterDeviceRegistry, IBlockTerminalRegistry
        {
            private readonly FakeCharacterDeviceRegistry _chars = new FakeCharacterDeviceRegistry();

            public List<FakeStation> Blocks { get; } = new List<FakeStation>();

            public CharList Chars => new CharList(_chars);

            public IReadOnlyList<IBlockTerminalEndpoint> BlockTerminals
            {
                get
                {
                    lock (Blocks)
                    {
                        return Blocks.ToArray();
                    }
                }
            }

            public IReadOnlyList<IMachineConsole> Devices => _chars.Devices;

            public bool IsBusy(string deviceName) => _chars.IsBusy(deviceName);

            public bool Attach(string deviceName, IConsoleTransport transport, string spec) => _chars.Attach(deviceName, transport, spec);

            public int Detach(string? deviceName) => _chars.Detach(deviceName);

            public bool IsShared(string deviceName) => _chars.IsShared(deviceName);

            public void PostAttach(string deviceName, IConsoleTransport transport, string spec) => _chars.PostAttach(deviceName, transport, spec);

            public void PostDetach(IConsoleTransport transport) => _chars.PostDetach(transport);

            /// <summary>Adds character ports to the inner fake.</summary>
            public readonly struct CharList
            {
                private readonly FakeCharacterDeviceRegistry _r;

                public CharList(FakeCharacterDeviceRegistry r) => _r = r;

                public void Add(IMachineConsole d) => _r.Add(d);
            }
        }

        /// <summary>A display station stand-in: tells the client which station it got, or the message.</summary>
        private sealed class FakeStation : IBlockTerminalEndpoint
        {
            private readonly object _gate = new object();
            private IBlockTerminalClient? _client;
            private int _fed;

            public FakeStation(string address, int model, string group, string kind = "3270")
            {
                Address = address;
                Model = model;
                Group = group;
                Kind = kind;
            }

            public string Kind { get; }

            public string Address { get; }

            public int Model { get; }

            public bool TakesAnyModel { get; set; }

            public string Group { get; }

            public BlockTerminalRequest? LastRequest { get; private set; }

            public int Fed => Volatile.Read(ref _fed);

            public bool IsBusy
            {
                get { lock (_gate) { return _client != null; } }
            }

            public string? Holder
            {
                get { lock (_gate) { return _client?.Holder; } }
            }

            public IBlockTerminalSession? TryConnect(BlockTerminalRequest request, IBlockTerminalClient client)
            {
                lock (_gate)
                {
                    if (_client != null) return null;
                    _client = client;
                }
                LastRequest = request;
                client.Write(Encoding.ASCII.GetBytes("STATION " + Address + "\r\n"));
                return new Session(this, true);
            }

            public IBlockTerminalSession ShowMessage(BlockTerminalRequest request, IBlockTerminalClient client, string message)
            {
                client.Write(Encoding.ASCII.GetBytes("MESSAGE " + message + "\r\n"));
                client.Close();
                return new Session(this, false);
            }

            private sealed class Session : IBlockTerminalSession
            {
                private readonly FakeStation _station;
                private readonly bool _holds;

                public Session(FakeStation station, bool holds)
                {
                    _station = station;
                    _holds = holds;
                }

                public void Feed(ReadOnlySpan<byte> bytes) => Interlocked.Add(ref _station._fed, bytes.Length);

                public void ClientGone()
                {
                    if (!_holds) return;
                    lock (_station._gate) { _station._client = null; }
                }
            }
        }
    }
}
