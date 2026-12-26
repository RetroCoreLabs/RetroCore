//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading.Tasks;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;
using RetroCore.Media.DiskFiles;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The NE2000 on the REAL host network, through the shared host path (pcap on the Microsoft
    /// KM-TEST Loopback Adapter, the way the ND-100 Ethernet card reaches the host).
    /// </summary>
    /// <remarks>
    /// <para>Setup on the host (docs/networking.md of the PC/AT package): a KM-TEST Loopback
    /// Adapter with the static address 192.168.199.1/24 and no gateway, and a pcap driver.
    /// Npcap never loops a frame it injects on a real network card back into the host's own
    /// stack; on the loopback adapter it does, so the host can talk to the guest.</para>
    /// <para>The machine is bound with the same option a user gives: <c>net=pcap</c>,
    /// <c>net-device=KM-TEST</c> (<c>--net=pcap --net-device=KM-TEST</c>). The guest is
    /// 192.168.199.41/24.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class PcAtNe2000LiveNetworkTests
    {
        // The guest's address and the host's address on the loopback adapter.
        private const string DefaultGuestIp = "192.168.199.41";
        private const string HostIp = "192.168.199.1";

        // The text the pcap backend matches against the adapter's description.
        private const string Adapter = "KM-TEST";

        /// <summary>
        /// PC-DOS 3.30 with the Crynwr packet driver: mTCP's ping of the host gets three
        /// replies, and three pings from the host to the guest (while mTCP's nc listens, so its
        /// stack answers) get replies.
        /// </summary>
        [Test]
        [Explicit("Live network test; needs the KM-TEST Loopback Adapter at 192.168.199.1/24 with a pcap driver, pcdos330.img in the PC/AT Disks folder and NE2000.COM, ping.exe and nc.exe in its Network folder")]
        public void PcDos330_Ne2000_PingsTheHost_AndAnswersTheHostsPing_OverTheLoopbackAdapter()
        {
            RequireLoopbackAdapter();
            // Run settings (dotnet test -- TestRunParameters.Parameter(name=...,value=...)):
            // hostpingfirst=true pings from this computer BEFORE the guest pings anything, and
            // skips the guest's ping; the card's address then reaches the pcap backend only from
            // its PAR registers (EthernetManager reads IEthernetStationAddress on every poll).
            // Two runs in a row with the same guestip and mac: the second is the case where
            // Windows still has the card in its ARP cache and sends unicast at once.
            // mac is the ne2000-mac custom value (XX:XX:XX:XX:XX:XX), so both runs use one address.
            bool hostPingFirst = bool.Parse(TestContext.Parameters.Get("hostpingfirst", "false"));
            string GuestIp = TestContext.Parameters.Get("guestip", DefaultGuestIp);
            string mac = TestContext.Parameters.Get("mac", "");
            // The hosts register the pcap factory at start; the test does the same.
            RetroIO.Network.Pcap.PcapEthernetBackend.RegisterFactory();
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            byte[] floppy = PcAtNe2000OsTests.ReadMedia(Path.Combine(media, "Disks", "pcdos330.img"));
            byte[] driver = PcAtNe2000OsTests.ReadMedia(Path.Combine(media, "Network", "crynwr-pktd11", "NE2000.COM"));
            byte[] ping = PcAtNe2000OsTests.ReadMedia(Path.Combine(media, "Network", "mtcp-2026-10-10", "ping.exe"));
            byte[] nc = PcAtNe2000OsTests.ReadMedia(Path.Combine(media, "Network", "mtcp-2026-10-10", "nc.exe"));
            // nc.exe needs more room: FDISK and the printer code page are not used here.
            floppy = FloppyFiles.Change(floppy,
                new[] { "EGA.CPI", "LCD.CPI", "FDISK.COM", "4201.CPI", "PRINTER.SYS" },
                new[]
                {
                    new DiskImageFileToAdd("NE2000.COM", driver),
                    new DiskImageFileToAdd("PING.EXE", ping),
                    new DiskImageFileToAdd("NC.EXE", nc),
                    new DiskImageFileToAdd("MTCP.CFG", Encoding.ASCII.GetBytes(
                        "PACKETINT 0x60\r\nIPADDR " + GuestIp + "\r\nNETMASK 255.255.255.0\r\nGATEWAY " + HostIp + "\r\n")),
                });

            PcAt386Machine machine = PcAtTestBios.New386(PcAtTestBios.Dtk386);
            machine.ConfigureFromArgs(mac.Length == 0
                ? new[] { "--net=pcap", "--net-device=" + Adapter }
                : new[] { "--net=pcap", "--net-device=" + Adapter, "--ne2000-mac=custom:" + mac });
            Assert.That(machine.Ethernet.Backend, Is.Not.Null, "net=pcap with net-device=KM-TEST gave no backend");
            StringBuilder log = new StringBuilder();
            try
            {
                Assert.That(machine.MountFloppy(0, floppy, "pcdos330-network.img"), Is.True, "mount the DOS floppy in A:");
                machine.Reset();
                PcAtNe2000OsTests.RunUntil(machine, "Enter new date", 400, log);
                PcAtNe2000OsTests.Type(machine, "\r");
                PcAtNe2000OsTests.RunUntil(machine, "Enter new time", 40, log);
                PcAtNe2000OsTests.Type(machine, "\r");
                PcAtNe2000OsTests.RunUntil(machine, "A>", 40, log);
                PcAtNe2000OsTests.Type(machine, "SET MTCPCFG=A:\\MTCP.CFG\r");
                PcAtNe2000OsTests.Type(machine, "NE2000 0x60 2 0x300\r");
                PcAtNe2000OsTests.RunUntil(machine, "My Ethernet address is", 200, log);

                TestContext.Out.WriteLine("after the packet driver loaded: the card has sent " + machine.Ethernet.TxFrames + " frame(s) and received " + machine.Ethernet.RxFrames);
                // Guest to host (not with hostpingfirst=true).
                string screen = "";
                bool guestPingOk = true;
                if (!hostPingFirst)
                {
                    PcAtNe2000OsTests.Type(machine, "PING -count 3 " + HostIp + "\r");
                    screen = PcAtNe2000OsTests.RunUntil(machine, "Replies received", 600, log);
                    TestContext.Out.WriteLine("guest ping:\n" + screen);
                    TestContext.Out.WriteLine("runt frames padded to 60 bytes: " + machine.Ethernet.RuntFramesPadded);
                    // Checked at the end, so the other direction is measured too.
                    guestPingOk = screen.Contains("Packets sent: 3, Replies received: 3");
                }

                // Host to guest: nc listens, so the mTCP stack runs and answers ARP and ping.
                PcAtNe2000OsTests.Type(machine, "NC -listen 2000\r");
                PcAtNe2000OsTests.RunUntil(machine, "Waiting", 200, log);
                TestContext.Out.WriteLine("before the host's first ping: the card has sent " + machine.Ethernet.TxFrames + " frame(s) and received " + machine.Ethernet.RxFrames);
                int replies = 0;
                using (Ping pinger = new Ping())
                {
                    for (int p = 0; p < 3; p++)
                    {
                        Task<PingReply> reply = pinger.SendPingAsync(IPAddress.Parse(GuestIp), 3000);
                        while (!reply.IsCompleted)
                        {
                            machine.Run(500_000);
                            machine.Ethernet.Poll();
                        }
                        TestContext.Out.WriteLine("host ping " + p + ": " + reply.Result.Status + " " + reply.Result.RoundtripTime + " ms");
                        if (reply.Result.Status == IPStatus.Success)
                        {
                            replies++;
                        }
                    }
                }
                TestContext.Out.WriteLine("RX " + machine.Ethernet.RxFrames + ", TX " + machine.Ethernet.TxFrames + ", padded " + machine.Ethernet.RuntFramesPadded);
                if (!hostPingFirst)
                {
                    // The docs picture shows the guest's ping, which this mode does not run.
                    GuestDesktopDriver.DocsPicture(machine, "pc-dos-3.30", "05-ne2000-live-ping");
                }
                Assert.That(replies, Is.EqualTo(3), "the host's pings of the guest");
                Assert.That(guestPingOk, Is.True, "the guest's ping of the host (Windows answers a ping only when its firewall lets Echo Request in on the loopback adapter's network). Screen:\n" + screen);
            }
            finally
            {
                machine.Ethernet.Stop();
                machine.Dispose();
            }
        }

        // Fails with a plain message when the host has no KM-TEST Loopback Adapter with the
        // address 192.168.199.1.
        private static void RequireLoopbackAdapter()
        {
            NetworkInterface[] all = NetworkInterface.GetAllNetworkInterfaces();
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Description.IndexOf(Adapter, System.StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }
                UnicastIPAddressInformationCollection addresses = all[i].GetIPProperties().UnicastAddresses;
                for (int a = 0; a < addresses.Count; a++)
                {
                    if (addresses[a].Address.ToString() == HostIp)
                    {
                        return;
                    }
                }
                Assert.Fail("The KM-TEST Loopback Adapter is there but does not have the address " + HostIp + "/24. See the PC/AT networking page.");
            }
            Assert.Fail("This test needs the Microsoft KM-TEST Loopback Adapter with the address " + HostIp + "/24 and a pcap driver. See the PC/AT networking page.");
        }
    }
}
