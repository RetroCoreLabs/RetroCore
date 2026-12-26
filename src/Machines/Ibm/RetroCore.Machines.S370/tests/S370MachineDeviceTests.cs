//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Net.Sockets;
using System.Text;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Buses.S370Channel;
using RetroCore.Devices.S370.Console;
using RetroCore.Devices.S370.Display3270;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// The device list: entries read and checked by type name, channels and devices built from
    /// it, the console reaching the host, the 3270's TN3270 server started and stopped with the
    /// machine, and the operator keys.
    /// </summary>
    [TestFixture]
    public class S370MachineDeviceTests
    {
        [Test]
        public void An_entry_is_read_by_type_name_with_its_address_and_values()
        {
            S370DeviceRegistry registry = S370DeviceRegistry.CreateStandard();
            S370DeviceEntry? console = S370DeviceEntry.Parse("3215:01F", registry);
            Assert.That(console, Is.Not.Null);
            Assert.That(console!.TypeName, Is.EqualTo("3215"));
            Assert.That(console.Address, Is.EqualTo((ushort)0x01F));
            Assert.That(console.Channel, Is.EqualTo(0));

            S370DeviceEntry? display = S370DeviceEntry.Parse("3270:1C0:3270:4:127.0.0.1", registry);
            Assert.That(display!.Address, Is.EqualTo((ushort)0x1C0));
            Assert.That(display.Channel, Is.EqualTo(1));
            Assert.That(display.ToString(), Is.EqualTo("3270:1C0:3270:4:127.0.0.1"));

            Assert.That(S370DeviceEntry.Parse("none", registry), Is.Null);
        }

        [TestCase("9999:009", Description = "unknown type")]
        [TestCase("3215:9", Description = "address not three digits")]
        [TestCase("3215:00G", Description = "address not hex")]
        [TestCase("3215", Description = "address missing")]
        [TestCase("3215:009:1", Description = "a value too many")]
        [TestCase("3270:0C0:3270:2", Description = "listen address missing")]
        [TestCase("3270:0C0:70000:2:127.0.0.1", Description = "port out of range")]
        [TestCase("3270:0C0:3270:6:127.0.0.1", Description = "model out of range")]
        [TestCase("3270:0C0:3270:2:localhost", Description = "listen address not IPv4")]
        public void A_bad_entry_is_refused(string text)
        {
            Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse(text, S370DeviceRegistry.CreateStandard()));
        }

        [Test]
        public void Two_devices_at_one_address_are_refused_and_the_old_list_stays()
        {
            System370Machine m = new System370Machine();
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--device1=1052:009" }));
            Assert.That(m.InstalledDevices.Count, Is.EqualTo(1));
            Assert.That(m.InstalledDevices[0].Entry.ToString(), Is.EqualTo("3215:009"));
        }

        [Test]
        public void A_position_past_the_last_is_refused()
        {
            System370Machine m = new System370Machine();
            Assert.DoesNotThrow(() => m.ConfigureFromArgs(new[] { "--device127=3215:01F" }), "a turnkey 5 configuration has 71 devices");
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--device128=3215:01F" }));
        }

        [Test]
        public void A_block_multiplexer_channel_is_refused_on_System360()
        {
            System360Machine m = new System360Machine();
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--channel0=block-multiplexer" }));
        }

        [Test]
        public void The_default_list_is_one_3215_at_009_and_it_is_the_primary_console()
        {
            System370Machine m = new System370Machine();
            Assert.That(m.InstalledDevices.Count, Is.EqualTo(1));
            Assert.That(m.InstalledDevices[0].Device, Is.InstanceOf<S370ConsolePrinterKeyboard>());
            Assert.That(m.Consoles.Count, Is.EqualTo(1));
            Assert.That(m.PrimaryConsole.Name, Is.EqualTo("3215-009"));
        }

        [Test]
        public void The_console_list_follows_the_device_list()
        {
            System370Machine m = new System370Machine();
            m.ConfigureFromArgs(new[] { "--device0=none", "--device3=1052:01F" });
            Assert.That(m.Consoles.Count, Is.EqualTo(1));
            Assert.That(m.PrimaryConsole.Name, Is.EqualTo("1052-01F"));

            m.ConfigureFromArgs(new[] { "--device3=none" });
            Assert.That(m.Consoles.Count, Is.EqualTo(0));
            Assert.Throws<InvalidOperationException>(() => _ = m.PrimaryConsole);
        }

        [Test]
        public void SIO_to_the_default_console_gives_CC0_and_the_text_reaches_the_host()
        {
            System370Machine m = new System370Machine();
            m.ConfigureFromArgs(new[] { "--instructions-per-second=1000000" });
            StringBuilder host = new StringBuilder();
            m.PrimaryConsole.OnByteOutput += b => host.Append((char)b);
            ((IProgramLoadable)m).LoadProgram(WriteImage(), false);

            m.Run(1);
            Assert.That(m.S370.Registers.ConditionCode, Is.EqualTo(0), "SIO 009 started");

            // 3215: two characters, carrier return and line feed take well under 1 s of
            // machine time, which is 1,000,000 instructions at this rate.
            m.Run(1_000_000);
            Assert.That(m.S370.Registers.PC, Is.EqualTo(0x123u), "I/O interruption taken");
            Assert.That(host.ToString(), Is.EqualTo("HI\r\n"));
        }

        [Test]
        public void The_console_speed_setting_chooses_instant_or_real_printing()
        {
            System370Machine m = new System370Machine();
            m.ConfigureFromArgs(new[] { "--instructions-per-second=1000000" });
            ((IProgramLoadable)m).LoadProgram(WriteImage(), false);
            m.Run(1_000);
            Assert.That(m.S370.Registers.PC, Is.EqualTo(0x123u), "instant is the default: interrupted within 1 ms");

            m = new System370Machine();
            m.ConfigureFromArgs(new[] { "--instructions-per-second=1000000", "--console-speed=real" });
            ((IProgramLoadable)m).LoadProgram(WriteImage(), false);
            m.Run(100_000);
            Assert.That(m.S370.Registers.PC, Is.Not.EqualTo(0x123u), "two characters and the new line take 188 ms");
            m.Run(200_000);
            Assert.That(m.S370.Registers.PC, Is.EqualTo(0x123u));
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--console-speed=fast" }));
        }

        [Test]
        public void SIO_to_an_address_the_list_does_not_hold_answers_not_operational()
        {
            System370Machine m = new System370Machine();
            byte[] image = WriteImage();
            image[0x203] = 0x0A; // SIO X'00A': no device there.
            ((IProgramLoadable)m).LoadProgram(image, false);
            m.Run(1);
            Assert.That(m.S370.Registers.ConditionCode, Is.EqualTo(3));
        }

        [Test]
        public void The_3270_server_starts_with_the_machine_and_stops_when_it_is_disposed()
        {
            System370Machine m = new System370Machine();
            m.ConfigureFromArgs(new[] { "--device1=3270:0C0:0:2:127.0.0.1" });
            Tn3270Service service = (Tn3270Service)m.InstalledDevices[1].Service!;
            Assert.That(m.InstalledDevices[1].Device, Is.InstanceOf<Ibm3270Display>());

            ((IProgramLoadable)m).LoadProgram(WriteImage(), false);
            m.Run(1);
            int port = service.Server.LocalPort;
            Assert.That(port, Is.GreaterThan(0), "listening after the first run");
            Assert.That(m.Problems.Count, Is.EqualTo(0));
            Assert.That(PortIsFree(port), Is.False, "the server holds the port");

            m.Dispose();
            Assert.That(PortIsFree(port), Is.True, "the port is free again after Dispose");
        }

        /// <summary>
        /// The same with a TN3270 client connected before the machine is disposed.
        /// </summary>
        /// <remarks>
        /// Covers a defect seen 2026-12-02: when Dispose stopped the listener before the accept
        /// thread went back into AcceptTcpClient, that call threw InvalidOperationException
        /// ("Not listening"), which the accept loop did not catch, and the whole test host died.
        /// Tn3270Server.AcceptLoop now treats it as the way out while disposing.
        /// </remarks>
        [Test]
        public void The_3270_server_stops_cleanly_with_a_client_connected()
        {
            System370Machine m = new System370Machine();
            m.ConfigureFromArgs(new[] { "--device1=3270:0C0:0:2:127.0.0.1" });
            Tn3270Service service = (Tn3270Service)m.InstalledDevices[1].Service!;
            m.StartHostServices();
            int port = service.Server.LocalPort;
            using (TcpClient client = new TcpClient())
            {
                client.Connect("127.0.0.1", port);
                Assert.That(client.Connected, Is.True);
                m.Dispose();
            }

            Assert.That(PortIsFree(port), Is.True);
        }

        /// <summary>Whether a loopback TCP port can be listened on right now.</summary>
        /// <param name="port">The port.</param>
        /// <returns>True when nothing holds it.</returns>
        private static bool PortIsFree(int port)
        {
            TcpListener probe = new TcpListener(System.Net.IPAddress.Loopback, port);
            try
            {
                probe.Start();
                return true;
            }
            catch (SocketException)
            {
                return false;
            }
            finally
            {
                probe.Stop();
            }
        }

        [Test]
        public void A_3270_port_in_use_is_reported_not_hidden()
        {
            TcpListener taken = new TcpListener(System.Net.IPAddress.Loopback, 0);
            taken.Start();
            System370Machine m = new System370Machine();
            try
            {
                int port = ((System.Net.IPEndPoint)taken.LocalEndpoint).Port;
                m.ConfigureFromArgs(new[] { "--device1=3270:0C0:" + port + ":2:127.0.0.1" });
                m.StartHostServices();
                Assert.That(m.Problems.Count, Is.EqualTo(1));
                Assert.That(m.Problems[0], Does.Contain("0C0"));
            }
            finally
            {
                m.Dispose();
                taken.Stop();
            }
        }

        [Test]
        public void The_request_key_gives_attention_at_the_console()
        {
            System370Machine m = new System370Machine();
            // TEST I/O before: nothing pending, CC 0. After REQUEST: CC 1 and the CSW unit
            // status (byte 4 of the CSW at 64) holds attention, bit 0 (GA22-7000-4 page 207).
            Assert.That(m.Channels.TestIo(0x009, false), Is.EqualTo(0));
            m.PressRequestKey(0x009);
            Assert.That(m.Channels.TestIo(0x009, false), Is.EqualTo(1));
            Assert.That(m.MainStorage[68] & 0x80, Is.EqualTo(0x80));
            Assert.Throws<ArgumentException>(() => m.PressRequestKey(0x00A));
        }

        [Test]
        public void The_restart_key_ends_a_disabled_wait_through_the_restart_new_PSW()
        {
            // PSW at 0 -> 0x200: LPSW 0x210, a disabled wait. Restart: old PSW to 8, new PSW
            // from 0 (GA22-7000-4 page 88), so the program starts again at 0x200.
            System370Machine m = new System370Machine();
            byte[] image = new byte[0x218];
            image[6] = 0x02;
            image[0x200] = 0x82;
            image[0x202] = 0x02;
            image[0x203] = 0x10;
            image[0x211] = 0x02;
            ((IProgramLoadable)m).LoadProgram(image, false);
            m.Run(10);
            Assert.That(m.S370.Registers.WaitState, Is.True);

            m.PressRestartKey();
            m.Run(1);
            Assert.That(m.MainStorage[9], Is.EqualTo((byte)0x02), "restart old PSW holds the wait PSW");
        }

        [Test]
        public void System360_has_no_restart_key()
        {
            System360Machine m = new System360Machine();
            Assert.Throws<InvalidOperationException>(() => m.PressRestartKey());
        }

        /// <summary>
        /// PSW at 0 -> 0x200. CAW at 72 -> CCW 0x300: write with carrier return (09), data at
        /// 0x400, SLI, count 2 ("HI" in EBCDIC, C8 C9). 0x200: SIO X'009' / LPSW 0x220.
        /// 0x220: wait PSW with channel 0 enabled. I/O new PSW at 120: disabled wait at 0x123.
        /// </summary>
        /// <returns>The image.</returns>
        private static byte[] WriteImage()
        {
            byte[] image = new byte[0x408];
            Put(image, 0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00);
            Put(image, 72, 0x00, 0x00, 0x03, 0x00);
            Put(image, 120, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x01, 0x23);
            Put(image, 0x200, 0x9C, 0x00, 0x00, 0x09, 0x82, 0x00, 0x02, 0x20);
            Put(image, 0x220, 0x80, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00);
            Put(image, 0x300, 0x09, 0x00, 0x04, 0x00, 0x20, 0x00, 0x00, 0x02);
            Put(image, 0x400, 0xC8, 0xC9);
            return image;
        }

        private static void Put(byte[] image, int at, params byte[] bytes) => bytes.CopyTo(image, at);
    }
}
