//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;
using RetroCore.Machines.PCAT.Tests;
using RetroCore.Machines.RiscV.Tests;
using NUnit.Framework;
using RetroCore.Media.DiskFiles;
using RetroCore.Buses.Isa;
using RetroCore.Devices.Isa;

namespace RetroCore.Machines.PCXT.Tests
{
    /// <summary>
    /// The PC/XT (machine pcxt) and its ISA slots: the same card list
    /// as the PC/AT (PcFamilyMachineBase), eight 8-bit slots, and the NE1000 network card the
    /// default card list puts in slot 1 at 320h on IRQ 3.
    /// </summary>
    [TestFixture]
    public class XtNe1000Tests
    {
        // The guest's address and the gateway's, and the mTCP configuration (keywords PACKETINT,
        // IPADDR, NETMASK, GATEWAY). The packet driver is on software interrupt 60h.
        private const string GuestIp = "10.0.2.15";
        private const string GatewayIpText = "10.0.2.2";
        private const string MtcpConfig =
            "PACKETINT 0x60\r\nIPADDR " + GuestIp + "\r\nNETMASK 255.255.255.0\r\nGATEWAY " + GatewayIpText + "\r\n";

        // How often the test's wire hands the gateway's replies to the card: every 5 000
        // instructions, about 120 000 XT clocks or 25 ms of guest time, near one host frame (the
        // hosts call EthernetManager.Poll once per frame). Until 2026-11-21 the wire was polled
        // only every 500 000 instructions. Measured that day in the failing run: one such slice
        // was 12.2 million clocks, 47 BIOS timer ticks, about 2.6 s of guest time, while mTCP's
        // ping sends one request every 20 ticks and gives each about a second; all three echo
        // replies were made at once and reached the card together at the next slice end, so
        // requests 0 and 1 had already timed out. A real wire brings a reply in microseconds.
        private const int PollInstructions = 5_000;

        /// <summary>
        /// The XT's slots are eight 8-bit slots, and the default card list fits the NE1000 in slot
        /// 1 at 320h on IRQ 3.
        /// </summary>
        [Test]
        public void Default_cards_put_the_ne1000_in_an_8_bit_slot_at_320h_irq_3()
        {
            PcXtMachine machine = new PcXtMachine();
            Assert.That(machine.Isa.SlotCount, Is.EqualTo(8));
            for (int slot = 1; slot <= 8; slot++)
            {
                Assert.That(machine.Isa.SlotWidth(slot), Is.EqualTo(IsaSlotWidth.Bits8), "slot " + slot);
            }
            Assert.That(machine.CardSetupProblems(), Is.Empty);
            // Slot 6 since 2026-11-20 (slot 1 holds the CGA card, slot 5 the printer card).
            Ne1000Card card = (Ne1000Card)machine.Isa.CardIn(6)!;
            IsaJumperSettings settings = machine.Isa.SettingsIn(6)!;
            Assert.That(Ne1000Card.BasePort(settings), Is.EqualTo(0x320u));
            Assert.That(Ne1000Card.IrqLine(settings), Is.EqualTo(3));
            Assert.That(card.Fitted, Is.True);
            machine.Dispose();
        }

        /// <summary>
        /// A 16-bit card does not go in the XT: the card list refuses the NE2000.
        /// </summary>
        [Test]
        public void Card_list_refuses_the_16_bit_ne2000()
        {
            PcXtMachine machine = new PcXtMachine();
            machine.ConfigureFromArgs(new[] { "--isa2=ne2000" });
            Assert.That(machine.Isa.CardIn(2), Is.Null, "a 16-bit card has no 8-bit slot to go in");
            Assert.That(machine.CardSetupProblems(), Is.Not.Empty);
            machine.Dispose();
        }

        /// <summary>
        /// PC-DOS 3.30 on the XT with the default NE1000: the Crynwr NE1000 packet driver finds the
        /// card at 320h on IRQ 3, and mTCP's ping gets three echo replies from the test gateway.
        /// </summary>
        /// <remarks>
        /// The PC-DOS 360 KB floppy is full, so the in-memory copy loses its two unused code page
        /// files (EGA.CPI, LCD.CPI) to make room for NE1000.COM, PING.EXE and MTCP.CFG; it is
        /// written to the temp folder and mounted from there. The media files are in the machine's
        /// media folder: Disks/pcdos330.img, Network/crynwr-pktd11/NE1000.COM (Crynwr packet
        /// driver collection, crynwr.com/drivers/pktd11.zip) and Network/mtcp-2026-10-10/ping.exe
        /// (mTCP, brutman.com/mTCP).
        /// </remarks>
        [Test]
        [Explicit("OS network test; needs pcdos330.img in the XT Disks folder, NE1000.COM and ping.exe in its Network folder, and an XT BIOS")]
        public void PcDos330_Ne1000PacketDriver_PingsTheTestGateway_OnXt()
        {
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcXtMachine));
            byte[] floppy = ReadMedia(Path.Combine(media, "Disks", "pcdos330.img"));
            byte[] driver = ReadMedia(Path.Combine(media, "Network", "crynwr-pktd11", "NE1000.COM"));
            byte[] ping = ReadMedia(Path.Combine(media, "Network", "mtcp-2026-10-10", "ping.exe"));
            floppy = FloppyFiles.Change(floppy,
                new[] { "EGA.CPI", "LCD.CPI" },
                new[]
                {
                    new DiskImageFileToAdd("NE1000.COM", driver),
                    new DiskImageFileToAdd("PING.EXE", ping),
                    new DiskImageFileToAdd("MTCP.CFG", Encoding.ASCII.GetBytes(MtcpConfig)),
                });
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-xt-ne1000-" + System.Guid.NewGuid().ToString("N") + ".img");
            File.WriteAllBytes(copy, floppy);

            PcXtMachine machine = new PcXtMachine();
            Ne1000Card card = (Ne1000Card)machine.Isa.CardIn(6)!;
            GatewayResponder gateway = new GatewayResponder();
            machine.Ethernet.SetBackend(gateway);
            machine.Ethernet.Start();
            StringBuilder log = new StringBuilder();
            try
            {
                Assert.That(machine.LoadFloppyDisk(0, copy), Is.True, "mount the DOS floppy in A:");
                machine.Reset();
                RunUntil(machine, "Enter new date", 400, log);
                Type(machine, "\r");
                RunUntil(machine, "Enter new time", 40, log);
                Type(machine, "\r");
                RunUntil(machine, "A>", 40, log);
                Type(machine, "SET MTCPCFG=A:\\MTCP.CFG\r");
                Type(machine, "NE1000 0x60 3 0x320\r");
                string driverScreen = RunUntil(machine, "My Ethernet address is", 400, log);
                Type(machine, "PING -count 3 " + GatewayIpText + "\r");
                string screen = RunUntil(machine, "Replies received", 800, log);
                machine.Ethernet.Stop();

                TestContext.Out.WriteLine(log.ToString());
                byte[] mac = card.StationAddress;
                string macText = mac[0].ToString("X2") + ":" + mac[1].ToString("X2") + ":" + mac[2].ToString("X2") + ":"
                    + mac[3].ToString("X2") + ":" + mac[4].ToString("X2") + ":" + mac[5].ToString("X2");
                Assert.That(driverScreen, Does.Contain("Packet driver for NE1000"), "the packet driver started. Screen:\n" + driverScreen);
                Assert.That(driverScreen, Does.Not.Contain("failed to initialize"), "the packet driver found the card. Screen:\n" + driverScreen);
                Assert.That(driverScreen, Does.Contain("Interrupt number 0x3 (3)"), "Screen:\n" + driverScreen);
                Assert.That(driverScreen, Does.Contain("I/O port 0x320 (800)"), "Screen:\n" + driverScreen);
                Assert.That(driverScreen, Does.Contain("My Ethernet address is " + macText), "the address in the card's PROM. Screen:\n" + driverScreen);
                Assert.That(screen, Does.Contain("Packets sent: 3, Replies received: 3, Replies lost: 0"), "all three replies came back. Screen:\n" + screen);
                Assert.That(gateway.EchoReplies, Is.EqualTo(3), "the gateway answered three echo requests");
            }
            finally
            {
                machine.Dispose();
                machine.ReleaseMedia(); // the drive holds the file open, as the host does until it lets the machine go
                File.Delete(copy);
            }
        }

        private static byte[] ReadMedia(string path)
        {
            Assert.That(File.Exists(path), Is.True, "This test needs " + path);
            return File.ReadAllBytes(path);
        }

        // Runs in 500 000-instruction slices (the wire polled every PollInstructions inside each),
        // until the MDA screen shows the text or the slices run out; returns the screen.
        private static string RunUntil(PcXtMachine machine, string text, int slices, StringBuilder log)
        {
            string screen = string.Empty;
            for (int i = 0; i < slices; i++)
            {
                Run(machine, 500_000);
                screen = ReadScreen(machine);
                if (screen.Contains(text))
                {
                    break;
                }
            }
            log.Append("---- waiting for ").Append(text).Append('\n').Append(screen);
            return screen;
        }

        private static void Type(PcXtMachine machine, string text)
        {
            IInputMachine input = machine;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\r')
                {
                    input.KeyDown(HostKey.Return);
                    Run(machine, 500_000);
                    input.KeyUp(HostKey.Return);
                    Run(machine, 500_000);
                }
                else
                {
                    input.TextInput(text[i]);
                    Run(machine, 1_500_000);
                }
            }
        }

        // Runs the instructions, handing the gateway's replies to the card every PollInstructions.
        private static void Run(PcXtMachine machine, int instructions)
        {
            for (int done = 0; done < instructions; done += PollInstructions)
            {
                machine.Run(PollInstructions);
                machine.Ethernet.Poll();
            }
        }

        // The 80x25 MDA text page at B0000h, one line per row.
        private static string ReadScreen(PcXtMachine machine)
        {
            StringBuilder sb = new StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    byte ch = machine.Bus.ReadMemory(machine.Video.VideoRamBase + (uint)((row * 80 + col) * 2));
                    sb.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : ' ');
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }
    }
}
