//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.CPU.S370;
using RetroCore.Devices.S370.Comm3705;
using RetroCore.Devices.S370.CommLines;
using RetroCore.Devices.S370.Ctc;
using RetroCore.Devices.S370.Display3270;
using RetroCore.Devices.S370.Tape;
using RetroCore.Devices.S370.UnitRecord;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// The tape, unit-record, 3287 and channel-to-channel types of the device list, the
    /// <c>clock</c> and <c>time-zone</c> settings, and the start and store-status keys.
    /// </summary>
    [TestFixture]
    public class S370MachineIoDeviceTests
    {
        /// <summary>A folder in %TEMP% for this test's files, deleted after it.</summary>
        private string _folder = string.Empty;

        /// <summary>The machines a test made; disposed in TearDown so their files and ports close.</summary>
        private readonly List<S370MachineBase> _machines = new List<S370MachineBase>();

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-s370-io-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _machines.Count; i++) _machines[i].Dispose();
            _machines.Clear();
            try
            {
                Directory.Delete(_folder, true);
            }
            catch (IOException)
            {
                // A file still open after a failed test; NUnit reports the failure itself.
            }
        }

        // ------------------------------------------------------------------ entries: read and refused

        [Test]
        public void A_tape_entry_reads_short_and_long_forms_and_refuses_bad_values()
        {
            string tape = NewTape("t.aws");
            S370DeviceRegistry r = NewMachine().DeviceTypes;
            Assert.That(S370DeviceEntry.Parse("3420:480", r)!.ToString(), Is.EqualTo("3420:480"));
            Assert.That(S370DeviceEntry.Parse("3420:480:" + tape + ":ro:6", r)!.Parameters.Length, Is.EqualTo(4));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3420:480:" + tape + ":rx", r))!.Message, Does.Contain("rw or ro"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3420:480:" + tape + ":ro:9", r))!.Message, Does.Contain("480"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3420:480:" + Path.Combine(_folder, "none.aws"), r))!.Message, Does.Contain("does not exist"));
        }

        [Test]
        public void Card_reader_entries_read_and_refuse_bad_values()
        {
            S370DeviceRegistry r = NewMachine().DeviceTypes;
            Assert.That(S370DeviceEntry.Parse("2540R:00C", r)!.TypeName, Is.EqualTo("2540R"));
            Assert.That(S370DeviceEntry.Parse("3505:00C:*:text:3505:127.0.0.1:B1", r)!.Parameters.Length, Is.EqualTo(6));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("2540R:00C:*:ebcdic", r))!.Message, Does.Contain("text or binary"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3505:00C:*:text:99999", r))!.Message, Does.Contain("deck port"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3505:00C:*:text:none:localhost", r))!.Message, Does.Contain("IPv4"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3505:00C:*:text:none:127.0.0.1:B3", r))!.Message, Does.Contain("B1 or B2"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("2540R:00C:" + Path.Combine(_folder, "none.txt"), r))!.Message, Does.Contain("does not exist"));
            Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("2540R:00C:*:text:3505", r), "a 2540 reader has no deck port");
        }

        [Test]
        public void Punch_and_printer_entries_read_and_refuse_bad_values()
        {
            S370DeviceRegistry r = NewMachine().DeviceTypes;
            Assert.That(S370DeviceEntry.Parse("2540P:00D:" + Path.Combine(_folder, "p.txt"), r)!.TypeName, Is.EqualTo("2540P"));
            Assert.That(S370DeviceEntry.Parse("3525:00D:*:binary:P1", r)!.Parameters.Length, Is.EqualTo(4));
            Assert.That(S370DeviceEntry.Parse("1403:00E:*:7", r)!.Parameters[2], Is.EqualTo("7"));
            Assert.That(S370DeviceEntry.Parse("3211:002:*", r)!.TypeName, Is.EqualTo("3211"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3525:00D:*:text:P4", r))!.Message, Does.Contain("P1, P2 or P3"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("1403:00E:*:5", r))!.Message, Does.Contain("2, 3, N1 or 7"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3211:002:" + Path.Combine(_folder, "no-such-folder", "p.txt"), r))!.Message, Does.Contain("folder"));
            Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3211:002:*:N1", r), "a 3211 has no model value");

            // The TCP port of a Hercules-style sockdev printer, last in the entry.
            Assert.That(S370DeviceEntry.Parse("1403:00E:*:N1:1403", r)!.Parameters[3], Is.EqualTo("1403"));
            Assert.That(S370DeviceEntry.Parse("1403:00E:*:N1:1403:0.0.0.0", r)!.Parameters.Length, Is.EqualTo(5));
            Assert.That(S370DeviceEntry.Parse("3211:002:*:3211:127.0.0.1", r)!.Parameters[2], Is.EqualTo("3211"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("1403:00E:*:N1:70000", r))!.Message, Does.Contain("printer port"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("1403:00E:*:N1:1403:localhost", r))!.Message, Does.Contain("IPv4"));
        }

        [Test]
        public void A_1403_with_a_port_is_not_ready_until_a_client_connects()
        {
            S370DeviceRegistry r = NewMachine().DeviceTypes;
            Assert.That(r.TryFind("1403", out IS370DeviceType? type), Is.True);
            S370InstalledDevice installed = type!.Create(S370DeviceEntry.Parse("1403:00E:*:N1:0", r)!);
            var printer = (RetroCore.Devices.S370.UnitRecord.S370Printer1403)installed.Device;
            Assert.That(printer.Ready, Is.False, "a sockdev printer has no client yet");
            Assert.That(installed.Service, Is.InstanceOf<S370PrinterPortService>());
            installed.Service!.Dispose();
        }

        [Test]
        public void A_3287_entry_reads_and_refuses_bad_values()
        {
            S370DeviceRegistry r = NewMachine().DeviceTypes;
            Assert.That(S370DeviceEntry.Parse("3287:0C7", r)!.TypeName, Is.EqualTo("3287"));
            Assert.That(S370DeviceEntry.Parse("3287:0C7:*:none:TSO:on:0C0", r)!.Parameters.Length, Is.EqualTo(6));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3287:0C7:*:own", r))!.Message, Does.Contain("shared or none"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3287:0C7:*:shared:TOOLONGNAME", r))!.Message, Does.Contain("group"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3287:0C7:*:shared:-:yes", r))!.Message, Does.Contain("TN3270E"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3287:0C7:*:shared:-:on:XYZ", r))!.Message, Does.Contain("partner"));
        }

        [Test]
        public void The_3287_values_reach_the_printer_settings()
        {
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3287:0C7:*:none:TSO:on:0c0" });
            Ibm3287Printer printer = (Ibm3287Printer)m.InstalledDevices[1].Device;
            Assert.That(printer.Ready, Is.False, "no output file and no client: not ready");
            Assert.That(m.InstalledDevices[1].BlockTerminal, Is.Null, "connection none: not on the shared server");
            m.ConfigureFromArgs(new[] { "--device1=3287:0C7" });
            Assert.That(m.InstalledDevices[1].BlockTerminal, Is.Not.Null, "shared by default");
        }

        [Test]
        public void A_3270_entry_takes_TN3270E_on_or_off_as_its_sixth_value()
        {
            S370DeviceRegistry r = NewMachine().DeviceTypes;
            Assert.That(S370DeviceEntry.Parse("3270:0C0:shared:2:127.0.0.1:-:on", r)!.Parameters.Length, Is.EqualTo(6));
            Assert.That(S370DeviceEntry.Parse("3270:0C0:shared:2:127.0.0.1:-", r)!.Parameters.Length, Is.EqualTo(5), "the form without it stays valid");
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3270:0C0:shared:2:127.0.0.1:-:maybe", r))!.Message, Does.Contain("TN3270E"));

            // An own server with TN3270E needs a device name (RFC 2355 section 7.1.4); the entry gives
            // it the station's address, so the display builds.
            S370MachineBase m = NewMachine();
            Assert.DoesNotThrow(() => m.ConfigureFromArgs(new[] { "--device1=3270:0C0:0:2:127.0.0.1:-:on" }));
        }

        [Test]
        public void A_CTC_entry_reads_and_refuses_bad_values()
        {
            S370DeviceRegistry r = NewMachine().DeviceTypes;
            Assert.That(S370DeviceEntry.Parse("3088:610:X:listen:127.0.0.1:17610", r)!.TypeName, Is.EqualTo("3088"));
            Assert.That(S370DeviceEntry.Parse("3088:611:Y:connect:localhost:18611:normal", r)!.Parameters.Length, Is.EqualTo(6));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3088:610:Z:listen:127.0.0.1:1", r))!.Message, Does.Contain("X or Y"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3088:610:X:call:127.0.0.1:1", r))!.Message, Does.Contain("listen or connect"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3088:610:X:listen:nowhere:1", r))!.Message, Does.Contain("IP address"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3088:610:Y:listen:127.0.0.1:1:high", r))!.Message, Does.Contain("X side"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3088:610:Y:connect:localhost:0", r))!.Message, Does.Contain("ConnectPort"));
            Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3088:610:X:listen", r), "too few values");
        }

        /// <summary>A relative read-only storage path is taken from the machine's ROMs folder, as every RetroCore ROM is; other files from the media folder.</summary>
        [Test]
        public void A_3705_read_only_storage_path_is_taken_from_the_ROMs_folder()
        {
            string roms = Path.Combine(_folder, "ROMs");
            string media = Path.Combine(_folder, "Media");
            Directory.CreateDirectory(Path.Combine(roms, "3705-ROS-CA23"));
            Directory.CreateDirectory(media);
            File.WriteAllBytes(Path.Combine(roms, "3705-ROS-CA23", "3705-ros-ca23.bin"), new byte[512]);
            Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [S370HostFiles.RomsVariable] = roms };
            S370HostFiles files = new S370HostFiles(media, names);
            S370DeviceRegistry r = new S370DeviceRegistry();
            r.Register(new S370Comm3705DeviceType(files));

            Assert.That(files.ResolveRom("3705-ROS-CA23/3705-ros-ca23.bin"), Is.EqualTo(Path.GetFullPath(Path.Combine(roms, "3705-ROS-CA23", "3705-ros-ca23.bin"))));
            Assert.That(files.Resolve("disk.cckd"), Is.EqualTo(Path.GetFullPath(Path.Combine(media, "disk.cckd"))));
            Assert.That(S370DeviceEntry.Parse("3705:660:II:128:3705-ROS-CA23/3705-ros-ca23.bin", r), Is.Not.Null);
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3705:660:II:128:3705-ROS-CA14/3705-ros-ca14.bin", r))!.Message,
                Does.Contain(Path.Combine(roms, "3705-ROS-CA14")).And.Contain("does not exist"));

            S370HostFiles noRoms = new S370HostFiles(media, new Dictionary<string, string>());
            Assert.That(noRoms.CheckRom("x.bin", out string error), Is.False);
            Assert.That(error, Does.Contain("no ROMs folder"));
        }

        [Test]
        public void A_3705_entry_reads_and_refuses_bad_values()
        {
            string rom = Path.Combine(_folder, "rom.bin");
            File.WriteAllBytes(rom, new byte[512]);
            string wrong = Path.Combine(_folder, "wrong.bin");
            File.WriteAllBytes(wrong, new byte[511]);
            S370DeviceRegistry r = NewMachine().DeviceTypes;
            Assert.That(S370DeviceEntry.Parse("3705:660", r)!.TypeName, Is.EqualTo("3705"));
            Assert.That(S370DeviceEntry.Parse("3705:660:I:48:" + rom, r)!.Parameters.Length, Is.EqualTo(4));
            Assert.That(S370DeviceEntry.Parse("3705:660:II-J:512:*", r), Is.Not.Null);
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3705:660:III", r))!.Message, Does.Contain("I, II or II-J"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3705:660:II:48", r))!.Message, Does.Contain("48K"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3705:660:II:128:" + wrong, r))!.Message, Does.Contain("512 bytes"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3705:660:II:128:" + wrong + "x", r))!.Message, Does.Contain("does not exist"));
            Assert.That("|" + S370DeviceOptions.Values + "|", Does.Contain("|3705|"), "in the choices");
            Assert.That(S370DeviceOptions.Labels, Does.Contain("|3705="));
            Assert.That(S370DeviceOptions.Parameters, Does.Contain("|3705=" + S370Comm3705DeviceType.Declaration));
            Assert.That(S370DeviceOptions.Description, Does.Contain("3705:660:II:128:*"), "in the help text");
        }

        [Test]
        public void A_2703_entry_reads_and_refuses_bad_values()
        {
            S370DeviceRegistry r = NewMachine().DeviceTypes;
            Assert.That(S370DeviceEntry.Parse("2703:020", r)!.TypeName, Is.EqualTo("2703"));
            Assert.That(S370DeviceEntry.Parse("2703:020:2741e:4:33320:127.0.0.1:134.5:leased", r)!.Parameters.Length, Is.EqualTo(7));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("2703:020:2740", r))!.Message, Does.Contain("tty, 2741c, 2741e or bsc"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("2703:020:tty:9", r))!.Message, Does.Contain("from 1 to 8"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("2703:020:bsc:5", r))!.Message, Does.Contain("1 to 4 lines"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("2703:020:tty:8:70000", r))!.Message, Does.Contain("0 to 65535"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("2703:020:tty:8:-:127.0.0.1:134.5555", r))!.Message, Does.Contain("three decimals"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("2703:020:tty:8:-:127.0.0.1:0:dial", r))!.Message, Does.Contain("switched or leased"));
            Assert.That("|" + S370DeviceOptions.Values + "|", Does.Contain("|2703|"), "in the choices");
            Assert.That(S370DeviceOptions.Labels, Does.Contain("|2703="));
            Assert.That(S370DeviceOptions.Parameters, Does.Contain("|2703=" + S370Tcu2703DeviceType.Declaration));
            Assert.That(S370DeviceOptions.Description, Does.Contain("2703:020:tty:8:33320"), "in the help text");
            Assert.That(S370DeviceOptions.Description, Does.Contain("2703:670:bsc:4:37670:127.0.0.1:2400:leased"), "the bsc form in the help text");
            Assert.That(S370DeviceEntry.Parse("2703:670:bsc:4:37670:127.0.0.1:2400:leased", r)!.Parameters.Length, Is.EqualTo(7));
        }

        [Test]
        public void A_2703_takes_one_device_address_per_line()
        {
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=2703:020:tty:4" });
            RunSense(m, 0x023, 1);
            Assert.That(m.Channels.StartIo(0x024, false), Is.EqualTo(3), "no fifth line");

            // A device at the third line's address is refused, and so is a set that runs past the channel's end.
            Assert.That(Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--device2=3215:022" }))!.Message, Does.Contain("both at device address 022"));
            Assert.That(Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--device1=2703:0FC:tty:8" }))!.Message, Does.Contain("run past the end of channel 0"));
        }

        [Test]
        [Timeout(30_000)]
        public void A_2703_teletype_line_is_reached_over_telnet()
        {
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=2703:020:tty:2:0" });
            m.StartHostServices();
            S370Tcu2703Service service = (S370Tcu2703Service)m.InstalledDevices[1].Service!;
            Assert.That(service.PortOf(1), Is.GreaterThan(0));
            using System.Net.Sockets.TcpClient client = new System.Net.Sockets.TcpClient("127.0.0.1", service.PortOf(0));
            System.Net.Sockets.NetworkStream stream = client.GetStream();
            stream.ReadTimeout = 10_000;

            // Enable chained to Write "OK" (TWX levels 1-8 in byte bits 0-7, level 8 a mark). One
            // program: loading another resets the machine, and the reset resets the 'enable'
            // latch (GA27-2703-2 page 15). The caller is there, so Enable ends when the line
            // sees the connection.
            byte[] image = Program(0x020, 0x27, 1);
            Put(image, 0x300, 0x27, 0x00, 0x04, 0x00, 0x60, 0x00, 0x00, 0x01);
            Put(image, 0x308, 0x01, 0x00, 0x04, 0x00, 0x20, 0x00, 0x00, 0x02);
            image[0x400] = 0xF3;
            image[0x401] = 0xD3;
            ((IProgramLoadable)m).LoadProgram(image, false);
            for (int i = 0; i < 400 && m.S370.Registers.PC != 0x123u; i++) m.Run(100_000);
            Assert.That(m.S370.Registers.PC, Is.EqualTo(0x123u), "the channel program ended");
            Assert.That(m.MainStorage[68], Is.EqualTo(0x0C), "channel end + device end");
            byte[] buffer = new byte[64];
            System.Text.StringBuilder got = new System.Text.StringBuilder();
            while (!got.ToString().EndsWith("OK", StringComparison.Ordinal))
            {
                int n = stream.Read(buffer, 0, buffer.Length);
                for (int i = 0; i < n; i++)
                {
                    if (buffer[i] >= 0x20 && buffer[i] < 0x7F) got.Append((char)buffer[i]);
                }
            }

            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new S370CommandModule());
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext(m);
            registry.BindContext(ctx);
            dispatcher.InvokeText("s370.line-status 020", ctx);
            Assert.That(ctx.Sink.Errors, Is.Empty);
            Assert.That(ctx.Sink.Lines[ctx.Sink.Lines.Count - 1], Does.Contain("IBM 2703 at 020").And.Contain("020 command -, enable on, DTR on, DSR on").And.Contain("021 command -, enable off"));
        }

        /// <summary>
        /// A binary synchronous line's far end is a TCP line end (TcpLineStation records): Set Mode,
        /// Enable and a Write of ENQ come out as request to send on, the bits of a character of
        /// marks, a pad, SYN SYN, ENQ and a pad (GA27-2703-2 page 58), and request to send off.
        /// </summary>
        [Test]
        [Timeout(30_000)]
        public void A_2703_binary_synchronous_line_is_reached_over_tcp()
        {
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=2703:070:bsc:2:0:127.0.0.1:2400:leased" });
            m.StartHostServices();
            S370Tcu2703Service service = (S370Tcu2703Service)m.InstalledDevices[1].Service!;
            Assert.That(service.PortOf(1), Is.GreaterThan(0), "a line end for each line");
            using System.Net.Sockets.TcpClient client = new System.Net.Sockets.TcpClient("127.0.0.1", service.PortOf(0));
            System.Net.Sockets.NetworkStream stream = client.GetStream();
            stream.ReadTimeout = 10_000;
            stream.Write(new byte[] { 1, 0, 1, TcpLineStation.Version });

            // The machine thread takes the hello and answers it; then the program runs (a reset
            // does not end the connection).
            ((IProgramLoadable)m).LoadProgram(WaitOnly(), false);
            for (int i = 0; i < 2000 && !stream.DataAvailable; i++) m.Run(10_000);
            Assert.That(ReadRecord(stream), Is.EqualTo(new byte[] { 1, TcpLineStation.Version }), "hello");

            byte[] image = Program(0x070, 0x23, 1);
            Put(image, 0x300, 0x23, 0x00, 0x04, 0x80, 0x60, 0x00, 0x00, 0x01);
            Put(image, 0x308, 0x27, 0x00, 0x04, 0x00, 0x60, 0x00, 0x00, 0x01);
            Put(image, 0x310, 0x01, 0x00, 0x04, 0x81, 0x20, 0x00, 0x00, 0x01);
            image[0x480] = 0x00;
            image[0x481] = 0x2D;
            ((IProgramLoadable)m).LoadProgram(image, false);
            for (int i = 0; i < 400 && m.S370.Registers.PC != 0x123u; i++) m.Run(100_000);
            Assert.That(m.S370.Registers.PC, Is.EqualTo(0x123u), "the channel program ended");
            Assert.That(m.MainStorage[68], Is.EqualTo(0x0C), "channel end + device end");

            Assert.That(ReadRecord(stream), Is.EqualTo(new byte[] { 2, 1 }), "request to send on");
            byte[] bits = ReadRecord(stream);
            Assert.That(bits[0], Is.EqualTo(3));
            int count = (bits[1] << 8) | bits[2];
            Assert.That(count, Is.EqualTo(6 * 8));
            Assert.That(bits.AsSpan(3, 6).ToArray(), Is.EqualTo(new byte[] { 0xFF, 0xFF, 0x32, 0x32, 0x2D, 0xFF }));
            Assert.That(ReadRecord(stream), Is.EqualTo(new byte[] { 2, 0 }), "request to send off");
        }

        /// <summary>
        /// A binary synchronous line set given <c>call</c> calls its far end itself (here a plain
        /// listener in the test): the line end sends its hello first, and the line status names what
        /// it calls. Only bsc lines with a port may call.
        /// </summary>
        [Test]
        [Timeout(30_000)]
        public void A_2703_binary_synchronous_line_can_call_its_far_end()
        {
            System.Net.Sockets.TcpListener far = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            far.Start();
            try
            {
                int port = ((System.Net.IPEndPoint)far.LocalEndpoint).Port;
                S370MachineBase m = NewMachine();
                m.ConfigureFromArgs(new[] { "--device1=2703:070:bsc:1:" + port + ":127.0.0.1:2400:leased:call" });
                m.StartHostServices();
                S370Tcu2703Service service = (S370Tcu2703Service)m.InstalledDevices[1].Service!;
                Assert.That(service.Status(0x070), Does.Contain("calls 127.0.0.1:" + port));
                using System.Net.Sockets.TcpClient client = far.AcceptTcpClient();
                System.Net.Sockets.NetworkStream stream = client.GetStream();
                stream.ReadTimeout = 10_000;
                Assert.That(ReadRecord(stream), Is.EqualTo(new byte[] { 1, TcpLineStation.Version }), "the caller's hello comes first");
                m.Dispose();
            }
            finally
            {
                far.Stop();
            }

            S370Tcu2703DeviceType type = new S370Tcu2703DeviceType();
            Assert.That(type.Check(new S370DeviceEntry("2703", 0x020, new[] { "020", "tty", "1", "5000", "127.0.0.1", "0", "switched", "call" }), out string error), Is.False);
            Assert.That(error, Does.Contain("only for bsc"));
            Assert.That(type.Check(new S370DeviceEntry("2703", 0x070, new[] { "070", "bsc", "1", "5000", "far-machine", "0", "leased", "call" }), out _), Is.True, "a host name is taken");
            Assert.That(type.Check(new S370DeviceEntry("2703", 0x070, new[] { "070", "bsc", "1", "5000", "far-machine", "0", "leased", "listen" }), out _), Is.False, "a listen address is an IP address");
        }

        [Test]
        public void A_3705_without_its_ROM_does_not_answer_and_the_machine_says_why()
        {
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3705:660" });
            ((IProgramLoadable)m).LoadProgram(WaitOnly(), false);
            m.Run(10_000);
            Put(m.MainStorage, 72, 0x00, 0x00, 0x03, 0x00);
            Put(m.MainStorage, 0x300, 0x04, 0x00, 0x04, 0x00, 0x20, 0x00, 0x00, 0x01);
            Assert.That(m.Channels.StartIo(0x660, false), Is.EqualTo(3));
            m.Run(10_000);
            Assert.That(m.Problems.Count, Is.EqualTo(1));
            Assert.That(m.Problems[0], Does.Contain("3705 at 660").And.Contain("no read-only storage"));
            Assert.That(m.Comm3705Status(0x660), Does.Contain("LOAD on").And.Contain("IPL PHASE 2").And.Contain("offline"));
        }

        [Test]
        public void A_3705_runs_on_the_scheduler_with_its_keys()
        {
            // Level 1: the store it must begin with; LA 1,X'001C', OUT 1,X'57' (reset the system reset and level 3);
            // LA 1,X'8000', OUT 1,X'77' (end the load); EXIT.
            byte[] image = new byte[512];
            byte[] program = { 0x00, 0x82, 0xB9, 0x20, 0x00, 0x1C, 0x51, 0x74, 0xB9, 0x20, 0x80, 0x00, 0x71, 0x74, 0xB8, 0x40 };
            program.CopyTo(image, 0x10);
            string rom = Path.Combine(_folder, "test.bin");
            File.WriteAllBytes(rom, image);
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3705:660:II:64:" + rom });
            Ibm3705Controller c = (Ibm3705Controller)m.InstalledDevices[1].Schedulable!;
            byte[] wait = WaitOnly();
            Put(wait, 120, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x01, 0x23);
            ((IProgramLoadable)m).LoadProgram(wait, false);
            for (int i = 0; i < 100 && c.Cpu.IplPhase != 0; i++) m.Run(10_000);
            Assert.That(c.Cpu.IplPhase, Is.Zero, "its program ran");
            Assert.That(c.Storage.Length, Is.EqualTo(64 * 1024));
            Put(m.MainStorage, 72, 0x00, 0x00, 0x03, 0x00);
            Put(m.MainStorage, 0x300, 0x04, 0x00, 0x04, 0x00, 0x20, 0x00, 0x00, 0x01);
            m.MainStorage[0x400] = 0xFF;
            Assert.That(m.Channels.StartIo(0x660, false), Is.Zero);
            Assert.That(m.MainStorage[0x400], Is.Zero, "sense: initialized, no error");

            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new S370CommandModule());
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext(m);
            registry.BindContext(ctx);
            dispatcher.InvokeText("s370.3705-status 660", ctx);
            Assert.That(ctx.Sink.Lines[ctx.Sink.Lines.Count - 1], Does.Contain("IPL PHASE 0").And.Contain("online, initialized"));
            dispatcher.InvokeText("s370.button 660 load", ctx);
            Assert.That(c.Cpu.IplPhase, Is.EqualTo(2));
            for (int i = 0; i < 100 && c.Cpu.IplPhase != 0; i++) m.Run(10_000);
            Assert.That(c.Cpu.IplPhase, Is.Zero);
            dispatcher.InvokeText("s370.button 660 interrupt", ctx);
            Assert.That(c.Cpu.Registers.State.Requests7F & 0x0200, Is.EqualTo(0x0200));
            dispatcher.InvokeText("s370.button 660 disable", ctx);
            Assert.That(c.Adapter.EnableSwitch, Is.False);
            dispatcher.InvokeText("s370.button 660 enable", ctx);
            Assert.That(c.Adapter.EnableSwitch, Is.True);
            dispatcher.InvokeText("s370.3705-status 009", ctx);
            Assert.That(ctx.Sink.Errors[ctx.Sink.Errors.Count - 1], Does.Contain("not a 3705"));
        }

        [Test]
        public void A_3705_line_file_gives_it_lines_and_a_wrong_one_is_refused()
        {
            string lines = Path.Combine(_folder, "lines.txt");
            File.WriteAllText(lines, "line 020 speed=9600 station=3274 address=C1\nline 023 station=tcp\n");
            string wrong = Path.Combine(_folder, "wrong.txt");
            File.WriteAllText(wrong, "line 020\nline 999\n");
            S370MachineBase m = NewMachine();
            S370DeviceRegistry r = m.DeviceTypes;
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3705:660:II:128:*:" + wrong, r))!.Message, Does.Contain("line 2").And.Contain("020 to 07F"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3705:660:II:128:*:" + wrong + "x", r))!.Message, Does.Contain("does not exist"));
            m.ConfigureFromArgs(new[] { "--device1=3705:660:II:128:*:" + lines, "--device2=3705:661" });
            ((IProgramLoadable)m).LoadProgram(WaitOnly(), false);
            m.Run(10_000);

            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new S370CommandModule());
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext(m);
            registry.BindContext(ctx);
            dispatcher.InvokeText("s370.line-status 660", ctx);
            string text = string.Join("\n", ctx.Sink.Lines);
            Assert.That(text, Does.Contain("2 line(s)").And.Contain("020 9600 bps Ibm3274").And.Contain("023 9600 bps Tcp"));
            Assert.That(text, Does.Match("023 .* port [1-9]"), "it listens");
            dispatcher.InvokeText("s370.line-status 661", ctx);
            Assert.That(string.Join("\n", ctx.Sink.Lines), Does.Contain("no lines").And.Contain("station=none"));
        }

        [Test]
        public void The_displays_of_an_sna_3274_are_offered_through_the_shared_3270_server()
        {
            string lines = Path.Combine(_folder, "sna.txt");
            File.WriteAllText(lines, "line 020 station=3274 lus=2 model=3\nline 021 station=3274\n");
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3705:660:II:128:*:" + lines });
            string bad = Path.Combine(_folder, "bad.txt");
            File.WriteAllText(bad, "line 020 station=tcp lus=1\n");
            S370InstalledDevice d = m.InstalledDevices[1];
            Assert.That(d.MoreBlockTerminals.Length, Is.EqualTo(2), "two LUs on 020, none on 021");
            Tn3270SharedEndpoint first = (Tn3270SharedEndpoint)d.MoreBlockTerminals[0];
            Tn3270SharedEndpoint second = (Tn3270SharedEndpoint)d.MoreBlockTerminals[1];
            Assert.That(first.Address, Is.EqualTo("660-020-02"));
            Assert.That(second.Address, Is.EqualTo("660-020-03"));
            Assert.That(first.Station, Is.InstanceOf<Ibm3274SnaUnit>());
            Assert.That(((Ibm3274SnaUnit)first.Station).Model, Is.EqualTo(3));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3705:660:II:128:*:" + bad, m.DeviceTypes))!.Message,
                Does.Contain("lus is for station=3274"));
        }

        // ------------------------------------------------------------------ SIO + Sense through the machine

        [Test]
        public void A_mounted_read_only_tape_answers_Sense_with_ready_load_point_and_file_protect()
        {
            string tape = NewTape("t.aws");
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3420:480:" + tape + ":ro" });
            Assert.That(m.InstalledDevices[1].Device, Is.InstanceOf<S370TapeDrive>());
            RunSense(m, 0x480, 24);
            Assert.That(m.MainStorage[0x400], Is.EqualTo((byte)0x00), "sense byte 0: no error");

            // GA32-0021-1 pages 39-45: byte 1 = TU status A (40) + load point (08) + file protect (02).
            Assert.That(m.MainStorage[0x401], Is.EqualTo((byte)0x4A), "sense byte 1");
        }

        [Test]
        public void A_tape_unit_with_no_tape_answers_Sense_with_intervention_required()
        {
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3420:480" });
            RunSense(m, 0x480, 24);
            Assert.That(m.MainStorage[0x400] & 0x40, Is.EqualTo(0x40), "sense byte 0 intervention required");
        }

        [Test]
        public void A_2540_reader_with_an_empty_hopper_answers_Sense_with_intervention_required()
        {
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=2540R:00C" });
            Assert.That(m.InstalledDevices[1].Device, Is.InstanceOf<S370CardReader2540>());
            RunSense(m, 0x00C, 1);
            Assert.That(m.MainStorage[0x400], Is.EqualTo(S370CardReader2540.SenseInterventionRequired));
        }

        [Test]
        public void A_3505_with_a_deck_file_reads_the_first_card_through_the_machine()
        {
            string deck = Path.Combine(_folder, "job.txt");
            File.WriteAllText(deck, "ABC\nDEF\n");
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3505:00C:" + deck });

            // The deck is taken at the reader's first tick, then the run-in takes machine time:
            // run a wait until the run-in's device end has come, then read one card.
            byte[] image = Program(0x00C, S370CardReader3505.CommandReadFeed, 80);
            ((IProgramLoadable)m).LoadProgram(image, false);
            S370CardReader3505 reader = (S370CardReader3505)m.InstalledDevices[1].Device;
            for (int i = 0; i < 20 && !reader.Ready; i++) m.Run(100_000);
            Assert.That(reader.Ready, Is.True, "the deck went into the hopper and the start key was pressed");
        }

        [Test]
        public void A_1403_with_an_output_file_is_ready_and_answers_Sense_with_zero()
        {
            string paper = Path.Combine(_folder, "prt00e.txt");
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=1403:00E:" + paper });
            Assert.That(File.Exists(paper), Is.True, "the output file is made when the list is applied");
            S370Printer1403 printer = (S370Printer1403)m.InstalledDevices[1].Device;
            Assert.That(printer.Ready, Is.True);
            RunSense(m, 0x00E, 1);
            Assert.That(m.MainStorage[0x400], Is.EqualTo((byte)0x00));
        }

        [Test]
        public void A_1403_without_an_output_file_answers_Sense_with_intervention_required()
        {
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=1403:00E" });
            RunSense(m, 0x00E, 1);
            Assert.That(m.MainStorage[0x400], Is.EqualTo(S370Printer1403.SenseInterventionRequired));
        }

        [Test]
        public void A_punch_with_an_output_file_becomes_ready_when_the_machine_first_runs()
        {
            string cards = Path.Combine(_folder, "pch.txt");
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3525:00D:" + cards });
            ((IProgramLoadable)m).LoadProgram(WaitOnly(), false);
            S370CardPunch3525 punch = (S370CardPunch3525)m.InstalledDevices[1].Device;
            Assert.That(punch.Ready, Is.False, "not before the first run");
            m.Run(10);
            Assert.That(punch.Ready, Is.True, "the start key was pressed at the first run");
            Assert.That(File.Exists(cards), Is.True);
        }

        [Test]
        public void A_3287_with_an_output_file_answers_Sense_with_zero()
        {
            string paper = Path.Combine(_folder, "prt0c7.txt");
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3287:0C7:" + paper + ":none" });
            Assert.That(((Ibm3287Printer)m.InstalledDevices[1].Device).Ready, Is.True);
            RunSense(m, 0x0C7, 1);
            Assert.That(m.MainStorage[0x400], Is.EqualTo((byte)0x00));
        }

        [Test]
        public void A_CTC_X_side_answers_Sense_through_the_machine_without_a_link()
        {
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3088:610:X:listen:127.0.0.1:0" });
            Assert.That(m.InstalledDevices[1].Device, Is.InstanceOf<S370CtcAdapter>());

            // Sense command byte (GA22-6983-0 Figure 1): with no command from the Y side, zero.
            RunSense(m, 0x610, 1);
            Assert.That(m.MainStorage[0x400], Is.EqualTo((byte)0x00));

            // The run started the listener; it closes with the machine.
            S370CtcLinkService link = (S370CtcLinkService)m.InstalledDevices[1].Service!;
            Assert.That(link.Adapter.ListenPort, Is.GreaterThan(0), "listening on a free port");
            Assert.That(m.Problems.Count, Is.EqualTo(0));
        }

        [Test]
        public void Changing_the_device_list_unregisters_the_old_devices_from_the_scheduler()
        {
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=1403:00E", "--device2=2540R:00C" });
            int with = m.DeviceScheduler!.DeviceCount;
            m.ConfigureFromArgs(new[] { "--device1=none", "--device2=none" });
            Assert.That(m.DeviceScheduler!.DeviceCount, Is.EqualTo(with - 2));
        }

        // ------------------------------------------------------------------ the clock setting

        [Test]
        public void The_clock_setting_moves_the_time_of_day_clock_between_machine_and_host_time()
        {
            S370MachineBase m = NewMachine();
            Assert.That(m.HostClock, Is.False, "machine time is the default");
            Assert.That(m.TodClock!.Source, Is.InstanceOf<S370MachineTimeSource>());
            m.ConfigureFromArgs(new[] { "--clock=host" });
            Assert.That(m.HostClock, Is.True);
            Assert.That(m.TodClock.Source, Is.InstanceOf<S370HostTimeSource>());
            m.ConfigureFromArgs(new[] { "--clock=machine" });
            Assert.That(m.TodClock.Source, Is.InstanceOf<S370MachineTimeSource>());
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--clock=wall" }));
        }

        [Test]
        public void On_a_System_360_the_clock_setting_moves_the_interval_timer()
        {
            System360Machine m = new System360Machine();
            _machines.Add(m);
            Assert.That(m.TodClock, Is.Null, "a System/360 has no time-of-day clock");
            Assert.That(m.S370.IntervalTimerSource, Is.InstanceOf<S370MachineTimeSource>());
            m.ConfigureFromArgs(new[] { "--clock=host" });
            Assert.That(m.S370.IntervalTimerSource, Is.InstanceOf<S370HostTimeSource>());
        }

        [Test]
        public void The_clock_starts_at_the_host_date_plus_the_time_zone()
        {
            S370MachineBase m = NewMachine();
            ulong gmt = Now(m);
            ulong expected = S370TodClock.ValueFromDate(DateTime.UtcNow);
            Assert.That(Seconds(expected, gmt), Is.LessThan(5.0), "starts at the host date, GMT");

            m.ConfigureFromArgs(new[] { "--time-zone=+0130" });
            Assert.That(m.TimeZone, Is.EqualTo(new TimeSpan(1, 30, 0)));
            Assert.That(Seconds(Now(m), gmt), Is.EqualTo(5400.0).Within(5.0), "an hour and a half ahead");
            m.ConfigureFromArgs(new[] { "--time-zone=-0500" });
            Assert.That(m.TimeZone, Is.EqualTo(TimeSpan.FromHours(-5)));
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--time-zone=+2400" }));
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--time-zone=0100" }));
        }

        [Test]
        public void A_reset_does_not_move_the_machine_time_clock_backwards()
        {
            S370MachineBase m = NewMachine();
            ((IProgramLoadable)m).LoadProgram(WaitOnly(), false);
            m.Run(10_000);
            ulong before = Now(m);
            m.Reset();
            Assert.That(Now(m), Is.GreaterThanOrEqualTo(before), "the scheduler restarts at zero; the clock goes on");
        }

        // ------------------------------------------------------------------ keys

        [Test]
        public void The_store_status_key_stores_only_in_the_stopped_state_and_the_start_key_leaves_it()
        {
            S370MachineBase m = NewMachine();
            m.S370.Registers.SetGeneral(5, 0x12345678);

            // GA22-7000-4 page 52, "CPU Power-On Reset": power-on performs initial CPU reset,
            // and a CPU reset that is not part of IPL leaves the CPU in the stopped state (page
            // 31). So a machine just switched on is stopped; the start key makes it operating
            // before the store-status key is tried outside the stopped state. (The test used to
            // assume a CPU that runs from power-on, which those pages contradict.)
            Assert.That(m.S370.Stopped, Is.True, "power-on leaves the CPU stopped (page 52)");
            m.PressStartKey();
            Assert.That(m.S370.Stopped, Is.False, "precondition: the start key made the CPU operating");
            Assert.That(m.PressStoreStatusKey(), Is.False, "not stopped: nothing stored");
            Assert.That(m.MainStorage[384 + 20], Is.EqualTo((byte)0x00));

            m.S370.CpuReset();
            Assert.That(m.S370.Stopped, Is.True);
            Assert.That(m.PressStoreStatusKey(), Is.True);
            Assert.That(m.MainStorage[384 + 20], Is.EqualTo((byte)0x12), "general register 5 at 384 + 4 x 5 (GA22-7000-4 page 54)");

            m.PressStartKey();
            Assert.That(m.S370.Stopped, Is.False, "the start key leaves the stopped state");
        }

        [Test]
        public void The_operator_keys_are_host_commands_for_an_attached_S370()
        {
            S370MachineBase m = NewMachine();
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new S370CommandModule());
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext(m);
            registry.BindContext(ctx);

            m.S370.CpuReset();
            Assert.That(dispatcher.InvokeText("s370.store-status", ctx).Success, Is.True);
            Assert.That(ctx.Sink.Lines[ctx.Sink.Lines.Count - 1], Does.Contain("status stored"));
            Assert.That(dispatcher.InvokeText("s370.start", ctx).Success, Is.True);
            Assert.That(m.S370.Stopped, Is.False);
            dispatcher.InvokeText("s370.load", ctx);
            Assert.That(ctx.Sink.Errors[ctx.Sink.Errors.Count - 1], Does.Contain("No IPL device"));
            dispatcher.InvokeText("s370.request 01F", ctx);
            Assert.That(ctx.Sink.Errors[ctx.Sink.Errors.Count - 1], Does.Contain("01F"));
            Assert.That(dispatcher.InvokeText("s370.request 009", ctx).Success, Is.True);
            Assert.That(dispatcher.InvokeText("s370.interrupt", ctx).Success, Is.True);
            Assert.That(dispatcher.InvokeText("s370.restart", ctx).Success, Is.True);
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>A machine that TearDown disposes.</summary>
        /// <returns>The machine.</returns>
        private S370MachineBase NewMachine()
        {
            System370Machine m = new System370Machine();
            _machines.Add(m);
            return m;
        }

        /// <summary>An AWS tape image with one block and a tape mark.</summary>
        /// <param name="name">File name in the test folder.</param>
        /// <returns>The full path.</returns>
        private string NewTape(string name)
        {
            string path = Path.Combine(_folder, name);
            using (AwsTapeImage image = AwsTapeImage.Create(path))
            {
                image.AppendBlock(new byte[] { 0xC1, 0xC2, 0xC3 });
                image.AppendTapeMark();
            }

            return path;
        }

        /// <summary>
        /// Load a program that does SIO with one CCW to a device and waits for its interruption,
        /// then run it: the I/O new PSW (disabled wait at 0x123) must be taken.
        /// </summary>
        /// <param name="m">The machine, its device list already set (the load resets it, clearing any status held).</param>
        /// <param name="address">Device address.</param>
        /// <param name="count">Sense byte count.</param>
        private static void RunSense(S370MachineBase m, ushort address, int count)
        {
            ((IProgramLoadable)m).LoadProgram(Program(address, 0x04, count), false);
            m.Run(1);
            Assert.That(m.S370.Registers.ConditionCode, Is.EqualTo(0), "SIO accepted");
            m.Run(100_000);
            Assert.That(m.S370.Registers.PC, Is.EqualTo(0x123u), "I/O new PSW taken");
            Assert.That((m.MainStorage[58] << 8) | m.MainStorage[59], Is.EqualTo((int)address), "interruption code = I/O address");
            Assert.That(m.MainStorage[68] & 0x0C, Is.EqualTo(0x0C), "channel end + device end");
            Assert.That(m.MainStorage[68] & 0x02, Is.EqualTo(0), "no unit check");
        }

        /// <summary>
        /// 0x200 SIO address (CAW at 72 -> CCW at 0x300, data to 0x400, SLI), then LPSW 0x220: a
        /// wait with every channel enabled and external interruptions off. I/O new PSW: disabled
        /// wait at 0x123.
        /// </summary>
        /// <param name="address">Device address.</param>
        /// <param name="command">CCW command code.</param>
        /// <param name="count">CCW count.</param>
        /// <returns>The storage image.</returns>
        private static byte[] Program(ushort address, byte command, int count)
        {
            byte[] image = new byte[0x500];
            Put(image, 0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00);
            Put(image, 72, 0x00, 0x00, 0x03, 0x00);
            Put(image, 120, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x01, 0x23);
            Put(image, 0x200, 0x9C, 0x00, (byte)(address >> 8), (byte)address, 0x82, 0x00, 0x02, 0x20);
            Put(image, 0x220, 0xFE, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00);
            Put(image, 0x300, command, 0x00, 0x04, 0x00, 0x20, 0x00, (byte)(count >> 8), (byte)count);
            return image;
        }

        /// <summary>A program that only waits, enabled for I/O.</summary>
        /// <returns>The storage image.</returns>
        private static byte[] WaitOnly()
        {
            byte[] image = new byte[0x300];
            Put(image, 0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00);
            Put(image, 0x200, 0x82, 0x00, 0x02, 0x20);
            Put(image, 0x220, 0xFE, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00);
            return image;
        }

        /// <summary>The clock value now.</summary>
        /// <param name="m">The machine.</param>
        /// <returns>The value.</returns>
        private static ulong Now(S370MachineBase m) => m.TodClock!.ValueAt(m.TodClock.Source.Nanoseconds);

        /// <summary>Seconds between two clock values (bit 51 = one microsecond).</summary>
        /// <param name="a">First.</param>
        /// <param name="b">Second.</param>
        /// <returns>a - b in seconds.</returns>
        private static double Seconds(ulong a, ulong b) => ((double)(long)(a - b) / S370TodClock.OneMicrosecond) / 1e6;

        private static void Put(byte[] image, int at, params byte[] bytes) => bytes.CopyTo(image, at);

        /// <summary>One TcpLineStation record: its type, then its payload.</summary>
        /// <param name="stream">The connection.</param>
        /// <returns>Type and payload.</returns>
        private static byte[] ReadRecord(System.Net.Sockets.NetworkStream stream)
        {
            byte[] head = new byte[3];
            stream.ReadExactly(head);
            byte[] record = new byte[1 + ((head[1] << 8) | head[2])];
            record[0] = head[0];
            stream.ReadExactly(record.AsSpan(1));
            return record;
        }

        /// <summary>A command context with the machine as host, running everything inline.</summary>
        private sealed class RecordingContext : ICommandContext
        {
            public RecordingContext(object host) => Host = host;

            public event ContextChanged? HostChanged;

            public object? Host { get; }

            public RecordingSink Sink { get; } = new RecordingSink();

            public ICommandOutputSink Output => Sink;

            public IDictionary<string, object?> State { get; } = new Dictionary<string, object?>();

            public IServiceProvider Services { get; } = new NullServices();

            public bool IsOnMachineThread => true;

            public void InvokeOnMachineThread(MachineThreadAction action)
            {
                action();
                _ = HostChanged;
            }

            private sealed class NullServices : IServiceProvider
            {
                public object? GetService(Type serviceType) => null;
            }
        }

        /// <summary>Keeps what the commands write.</summary>
        private sealed class RecordingSink : ICommandOutputSink
        {
            public List<string> Lines { get; } = new List<string>();

            public List<string> Errors { get; } = new List<string>();

            public void WriteText(string text) => Lines.Add(text);

            public void WriteLine(string line) => Lines.Add(line);

            public void WriteError(string message) => Errors.Add(message);

            public void WriteTable(ITableModel table)
            {
            }

            public void WriteTree(ITreeModel tree)
            {
            }

            public void WriteProgress(IProgressModel progress)
            {
            }
        }
    }
}
