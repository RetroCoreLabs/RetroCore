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
using RetroCore.Machines.RiscV.Tests;
using NUnit.Framework;
using RetroCore.Media.DiskFiles;
using RetroCore.Testing;
using RetroCore.Buses.Isa;
using RetroCore.Devices.Isa;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The NE2000 network card under real operating systems: each test starts an OS, loads its
    /// own NE2000 driver, and pings a test gateway on the card's network until the replies are on
    /// the screen.
    /// </summary>
    /// <remarks>
    /// <para>The gateway is <see cref="GatewayResponder"/>: a host network that answers ARP
    /// requests (RFC 826) and ICMP echo requests (RFC 792) for 10.0.2.2, so no host network
    /// adapter or administrator rights are needed. The guest is 10.0.2.15.</para>
    /// <para>The machine runs in slices, and the Ethernet manager is polled between slices, as
    /// the host's engine does between frames; a reply reaches the card at the next poll.</para>
    /// <para>Media: the OS images are in the PC/AT Disks folder of the media root. The network
    /// programs are in its Network folder, unpacked from the archives as their authors publish
    /// them: <c>crynwr-pktd11/NE2000.COM</c> from the Crynwr packet driver collection
    /// (crynwr.com/drivers/pktd11.zip, version 11.4.3, GPL) and
    /// <c>mtcp-2026-10-10/ping.exe</c> from mTCP (brutman.com/mTCP, mTCP_2026-10-10.zip, GPL).
    /// A test with a file missing fails and names the file.</para>
    /// </remarks>
    [TestFixture]
    public class PcAtNe2000OsTests
    {
        // The active title bar blue of Windows 95's windows on this board (measured on a saved
        // frame in PcAtWin95SoundBlasterTests).
        private const uint WindowsTitleBlue = 0x0000AAu;

        // Instructions per slice; the Ethernet manager is polled after each one.
        private const int Slice = 500_000;

        // The guest's address and the gateway's, as the mTCP configuration file gives them.
        private const string GuestIp = "10.0.2.15";
        private const string GatewayIpText = "10.0.2.2";

        // The mTCP configuration (keywords PACKETINT, IPADDR, NETMASK, GATEWAY: the names
        // ping.exe looks for). The packet driver is on software interrupt 60h.
        private const string MtcpConfig =
            "PACKETINT 0x60\r\nIPADDR " + GuestIp + "\r\nNETMASK 255.255.255.0\r\nGATEWAY " + GatewayIpText + "\r\n";

        /// <summary>
        /// Gets the folder the frames of the Windows 95 run go to (in the temp folder).
        /// </summary>
        public static string Windows95NetworkFolder => Path.Combine(Path.GetTempPath(), "retrocore-win95-ne2000");

        /// <summary>
        /// PC-DOS 3.30 on the 386 with the default NE2000 (300h, IRQ 2, which is IRQ 9 on the
        /// AT): the Crynwr packet driver finds the card, and mTCP's ping gets three echo replies
        /// from the test gateway.
        /// </summary>
        /// <remarks>
        /// The PC-DOS floppy is full, so the in-memory copy loses its two unused code page files
        /// (EGA.CPI, LCD.CPI) to make room for NE2000.COM, PING.EXE and MTCP.CFG. The image file
        /// itself is only read.
        /// </remarks>
        [Test]
        [Explicit("OS network test; needs pcdos330.img in the PC/AT Disks folder and NE2000.COM and ping.exe in the PC/AT Network folder")]
        public void PcDos330_Ne2000PacketDriver_PingsTheTestGateway_On386()
        {
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            byte[] floppy = ReadMedia(Path.Combine(media, "Disks", "pcdos330.img"));
            byte[] driver = ReadMedia(Path.Combine(media, "Network", "crynwr-pktd11", "NE2000.COM"));
            byte[] ping = ReadMedia(Path.Combine(media, "Network", "mtcp-2026-10-10", "ping.exe"));
            floppy = FloppyFiles.Change(floppy,
                new[] { "EGA.CPI", "LCD.CPI" },
                new[]
                {
                    new DiskImageFileToAdd("NE2000.COM", driver),
                    new DiskImageFileToAdd("PING.EXE", ping),
                    new DiskImageFileToAdd("MTCP.CFG", Encoding.ASCII.GetBytes(MtcpConfig)),
                });

            PcAt386Machine machine = PcAtTestBios.New386(PcAtTestBios.Dtk386);
            IsaJumperSettings settings = machine.Isa.SettingsIn(machine.Isa.SlotOf(machine.Ne2000))!;
            Assert.That(Ne2000Card.BasePort(settings), Is.EqualTo(0x300u), "the default NE2000 is at 300h");
            Assert.That(Ne2000Card.IrqLine(settings), Is.EqualTo(2), "the default NE2000 is on IRQ 2 (IRQ 9 on the AT)");
            GatewayResponder gateway = new GatewayResponder();
            machine.Ethernet.SetBackend(gateway);
            machine.Ethernet.Start();
            Assert.That(machine.MountFloppy(0, floppy, "pcdos330-network.img"), Is.True, "mount the DOS floppy in A:");
            machine.Reset();

            StringBuilder log = new StringBuilder();
            string screen = RunUntil(machine, "Enter new date", 400, log);
            Type(machine, "\r");
            screen = RunUntil(machine, "Enter new time", 40, log);
            Type(machine, "\r");
            screen = RunUntil(machine, "A>", 40, log);
            Type(machine, "SET MTCPCFG=A:\\MTCP.CFG\r");
            Type(machine, "NE2000 0x60 2 0x300\r");
            string driverScreen = RunUntil(machine, "My Ethernet address is", 200, log);
            Type(machine, "PING -count 3 " + GatewayIpText + "\r");
            screen = RunUntil(machine, "Replies received", 400, log);
            machine.Ethernet.Stop();

            TestContext.Out.WriteLine(log.ToString());
            TestContext.Out.WriteLine("ARP replies " + gateway.ArpReplies + ", echo replies " + gateway.EchoReplies);
            // The driver's own report: the card it found, on the interrupt and port it was
            // given, with the station address read from the card's PROM.
            byte[] mac = machine.Ne2000.StationAddress;
            string macText = mac[0].ToString("X2") + ":" + mac[1].ToString("X2") + ":" + mac[2].ToString("X2") + ":"
                + mac[3].ToString("X2") + ":" + mac[4].ToString("X2") + ":" + mac[5].ToString("X2");
            Assert.That(driverScreen, Does.Contain("Packet driver for NE2000"), "the packet driver started. Screen:\n" + driverScreen);
            Assert.That(driverScreen, Does.Not.Contain("failed to initialize"), "the packet driver found the card. Screen:\n" + driverScreen);
            Assert.That(driverScreen, Does.Contain("Interrupt number 0x9 (9)"), "IRQ 2 is IRQ 9 on the AT. Screen:\n" + driverScreen);
            Assert.That(driverScreen, Does.Contain("I/O port 0x300 (768)"), "Screen:\n" + driverScreen);
            Assert.That(driverScreen, Does.Contain("My Ethernet address is " + macText), "the address in the card's PROM. Screen:\n" + driverScreen);
            Assert.That(screen, Does.Contain("Packet sequence number 0 received from " + GatewayIpText), "the first reply is on the screen. Screen:\n" + screen);
            Assert.That(screen, Does.Contain("Packets sent: 3, Replies received: 3, Replies lost: 0"), "all three replies came back. Screen:\n" + screen);
            Assert.That(gateway.ArpReplies, Is.GreaterThanOrEqualTo(1), "the guest asked for the gateway's address");
            Assert.That(gateway.EchoReplies, Is.EqualTo(3), "the gateway answered three echo requests");
            Sun4m.Tests.FrameProof.AssertShowsSomething(machine.Video, "pcdos330-ne2000-ping-386", 0.02);
            GuestDesktopDriver.DocsPicture(machine, "pc-dos-3.30", "03-ne2000-ping");
            machine.Dispose();
        }

        /// <summary>
        /// The NE1000 (the 8-bit Novell card) in the AT's 8-bit slot 7 at 320h on IRQ 3, in place
        /// of the default NE2000: PC-DOS 3.30 with the Crynwr NE1000 packet driver, and mTCP's
        /// ping gets three echo replies from the test gateway.
        /// </summary>
        /// <remarks>
        /// <para>The NE1000's own machine, the PC/XT (machine pcxt),
        /// pings with it in <c>XtNe1000Tests</c>; this test proves the card in an 8-bit slot of the
        /// AT as well, which takes 8-bit cards as an XT does. The
        /// default COM2 card is taken out of slot 7 for it and the NE2000 out of slot 2, so the
        /// NE1000 is the only network card and IRQ 3 is free.</para>
        /// <para>The floppy is made as in the NE2000 test, with NE1000.COM from the same Crynwr
        /// collection.</para>
        /// </remarks>
        [Test]
        [Explicit("OS network test; needs pcdos330.img in the PC/AT Disks folder and NE1000.COM and ping.exe in the PC/AT Network folder")]
        public void PcDos330_Ne1000PacketDriver_InAn8BitSlot_PingsTheTestGateway_On386()
        {
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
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

            PcAt386Machine machine = PcAtTestBios.New386(PcAtTestBios.Dtk386);
            machine.ConfigureFromArgs(new[] { "--isa2=empty", "--isa7=ne1000,io=320,irq=3" });
            Assert.That(machine.CardSetupProblems(), Is.Empty);
            Assert.That(machine.Isa.SlotWidth(7), Is.EqualTo(IsaSlotWidth.Bits8), "slot 7 is an 8-bit slot");
            Ne1000Card card = (Ne1000Card)machine.Isa.CardIn(7)!;
            GatewayResponder gateway = new GatewayResponder();
            machine.Ethernet.SetBackend(gateway);
            machine.Ethernet.Start();
            Assert.That(machine.MountFloppy(0, floppy, "pcdos330-ne1000.img"), Is.True, "mount the DOS floppy in A:");
            machine.Reset();

            StringBuilder log = new StringBuilder();
            RunUntil(machine, "Enter new date", 400, log);
            Type(machine, "\r");
            RunUntil(machine, "Enter new time", 40, log);
            Type(machine, "\r");
            RunUntil(machine, "A>", 40, log);
            Type(machine, "SET MTCPCFG=A:\\MTCP.CFG\r");
            Type(machine, "NE1000 0x60 3 0x320\r");
            string driverScreen = RunUntil(machine, "My Ethernet address is", 200, log);
            Type(machine, "PING -count 3 " + GatewayIpText + "\r");
            string screen = RunUntil(machine, "Replies received", 400, log);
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
            Sun4m.Tests.FrameProof.AssertShowsSomething(machine.Video, "pcdos330-ne1000-ping-386", 0.02);
            GuestDesktopDriver.DocsPicture(machine, "pc-dos-3.30", "04-ne1000-ping");
            machine.Dispose();
        }

        /// <summary>
        /// MINIX 2.0.4 from its 64 MB hard disk on the 386: the card set in the boot monitor
        /// (<c>DPETH0=300:9:0</c>, an NE board at 300h on IRQ 9), the TCP/IP server started, the
        /// address set with <c>ifconfig</c> and <c>add_route</c>, and <c>ping</c> answered by the
        /// test gateway.
        /// </summary>
        /// <remarks>
        /// <para>When the TCP/IP server opens the card, MINIX's DP8390 driver writes the command
        /// register with 00h (<c>outb_reg0(dep, DP_CR, CR_PS_P0)</c>, line 809 of
        /// <c>/usr/src/kernel/dp8390.c</c> on this disk), and it transmits with 04h
        /// (<c>CR_TXP</c>, lines 424 and 938). The data sheet marks RD2-RD0 = 000 "Not Allowed";
        /// the chip treats it as "no operation" by Ronny's decision of 2026-11-16 (not measured
        /// on a real chip; see <c>Dp8390.WriteCommand</c>). Green since then: the screen shows
        /// "10.0.2.2 is alive".</para>
        /// <para>How the steps were found, on this disk (measured 2026-11-16): the boot monitor
        /// starts MINIX with no menu; <c>/etc/inet.conf</c> names only a pseudo IP network; the
        /// start-up scripts do not start the TCP/IP server (<c>/usr/bin/inet</c>), so it is
        /// started by hand; <c>shutdown -h now</c> returns to the monitor prompt (it ends in
        /// "d0p0"), where a setting typed applies to the next boot. A <c>shutdown -r</c> keeps
        /// the monitor's settings in memory and so loses one saved with <c>edparams</c>.</para>
        /// </remarks>
        [Test]
        [Explicit("OS network test; needs unittest-minix-2.0.4-64MB.img in the PC/AT HardDisks folder")]
        public void Minix204_HardDisk_Ne2000_PingsTheTestGateway_On386()
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", "unittest-minix-2.0.4-64MB.img");
            Assert.That(File.Exists(image), Is.True, "This test needs " + image);
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-minix-ne2000-" + System.Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", image);
            StringBuilder log = new StringBuilder();
            PcAt386Machine machine = PcAtTestBios.New386(PcAtTestBios.Dtk386);
            try
            {
                GatewayResponder gateway = new GatewayResponder();
                machine.Ethernet.SetBackend(gateway);
                machine.Ethernet.Start();
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True, "mount a copy of the MINIX hard disk on IDE unit 0");
                machine.Reset();
                RunUntil(machine, "login:", 3000, log);
                Type(machine, "root\r");
                RunUntil(machine, "#", 100, log);
                Type(machine, "echo 'eth0 DP8390 0 { default; };' > /etc/inet.conf\r");
                Type(machine, "clear; shutdown -h now\r");
                RunUntil(machine, "d0p0>", 400, log);
                Type(machine, "DPETH0=300:9:0\r");
                Type(machine, "boot\r");
                RunUntil(machine, "login:", 3000, log);
                Type(machine, "root\r");
                RunUntil(machine, "#", 100, log);
                Type(machine, "inet &\r");
                Type(machine, "clear; ifconfig -h " + GuestIp + " -n 255.255.255.0; add_route -g " + GatewayIpText + "; ping " + GatewayIpText + "\r");
                string screen = RunUntil(machine, "is alive", 400, log);
                machine.Ethernet.Stop();
                // MINIX's ping prints one line for a host that answers (seen 2026-11-16).
                Assert.That(screen, Does.Contain(GatewayIpText + " is alive"), "the gateway's reply is on the screen. Screen:\n" + screen);
                Assert.That(gateway.EchoReplies, Is.GreaterThanOrEqualTo(1), "the gateway answered an echo request");
                // The command line clears the screen first, so only the ping line and the prompt
                // are on it: 424 lit pixels of 720x400 (0.15%) on 2026-11-16. The floor is set
                // under that, not at the 2% used for a full screen.
                Sun4m.Tests.FrameProof.AssertShowsSomething(machine.Video, "minix204-ne2000-ping-386", 0.001);
                GuestDesktopDriver.DocsPicture(machine, "minix-2.0.4", "05-ne2000-ping");
                TestContext.Out.WriteLine(screen);
            }
            finally
            {
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "retrocore-minix-ne2000.txt"), log.ToString());
                // The machine holds the copy open while it is mounted, failed run or not; let go
                // of it first so it can be deleted.
                machine.UnmountHardDisk(0);
                machine.Dispose();
                try { File.Delete(copy); } catch (IOException) { }
            }
        }

        /// <summary>
        /// Slackware 3.3 on the 386 from its installed hard disk: the NE2000 driver loaded as a
        /// module (<c>modprobe ne io=0x300 irq=9</c>), the TCP/IP programs installed from disk n6
        /// of the N series, the address set with <c>ifconfig</c> and <c>route</c>, and
        /// <c>ping</c> answered three times by the test gateway.
        /// </summary>
        /// <remarks>
        /// <para>Why the hard disk and disk n6 (looked at 2026-11-18): the <c>color.gz</c> root
        /// floppy has <c>ifconfig</c> and <c>route</c> but no <c>ping</c>, and the A series that
        /// the install test puts on the hard disk has none of the three; they are all in
        /// <c>tcpip.tgz</c>, the one package on disk n6 (<c>/sbin/ifconfig</c>,
        /// <c>/sbin/route</c>, <c>/bin/ping</c>). The installed kernel is the one from the
        /// <c>bare.i</c> boot floppy, which has no network card driver built in, but the A
        /// series' <c>modules</c> package has <c>/lib/modules/2.0.30/net/ne.o</c> and
        /// <c>8390.o</c>.</para>
        /// <para>The hard disk is <c>unittest-slackware-3.3-installed.img</c>, made by
        /// <c>PcAtOtherOsBootTests.Slackware33_On386_InstallsOnTheHardDiskAndBootsFromIt</c>; it
        /// runs from a temporary copy, so the kept image is never written. Disk n6 is the
        /// release's <c>slakware/n6</c> folder of mirrors.edge.kernel.org/slackware/slackware-3.3/
        /// on a DOS floppy, made as the A series disks are (its source and checksums are in
        /// <c>slackware-3.3-n6-SOURCE.txt</c> beside it).</para>
        /// </remarks>
        [Test]
        [Explicit("OS network test; needs unittest-slackware-3.3-installed.img in the PC/AT HardDisks folder and slackware-3.3-n6.img in the PC/AT Disks folder")]
        public void Slackware33_HardDisk_Ne2000_PingsTheTestGateway_On386()
        {
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string image = Path.Combine(media, "HardDisks", "unittest-slackware-3.3-installed.img");
            Assert.That(File.Exists(image), Is.True, "This test needs " + image + " (made by PcAtOtherOsBootTests.Slackware33_On386_InstallsOnTheHardDiskAndBootsFromIt)");
            byte[] n6 = ReadMedia(Path.Combine(media, "Disks", "slackware-3.3-n6.img"));
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-slackware-ne2000-" + System.Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", image);
            File.SetAttributes(copy, FileAttributes.Normal);
            StringBuilder log = new StringBuilder();
            PcAt386Machine machine = PcAtTestBios.WithExtendedRam(PcAtTestBios.New386(PcAtTestBios.Dtk386), 15232);
            try
            {
                GatewayResponder gateway = new GatewayResponder();
                machine.Ethernet.SetBackend(gateway);
                machine.Ethernet.Start();
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True, "mount a copy of the Slackware hard disk on IDE unit 0");
                machine.Reset();
                RunUntil(machine, "darkstar login:", 6000, log);
                Type(machine, "root\r");
                RunUntil(machine, "darkstar:~#", 200, log);
                // The module's own report: Linux 2.0.30 drivers/net/ne.c prints the card it found.
                Type(machine, "clear; modprobe ne io=0x300 irq=9\r");
                string driverScreen = RunUntil(machine, "using IRQ 9", 400, log);
                // The disk goes in only now: with a DOS floppy in A: at power-on the BIOS would
                // start from it. INSTALL-$M prints INSTALL-DONE, which the typed line does not
                // hold, so the wait ends only when the shell has run every command.
                Assert.That(machine.MountFloppy(0, n6, "slackware-3.3-n6.img"), Is.True, "put disk n6 in A:");
                Type(machine, "clear; M=DONE; mount -t msdos /dev/fd0 /mnt; installpkg /mnt/tcpip.tgz; umount /mnt; echo INSTALL-$M\r");
                RunUntil(machine, "INSTALL-DONE", 4000, log);
                // Linux 2.0's ifconfig does not add the route to the local network; without it
                // "route add default gw" answers "SIOCADDRT: Network is unreachable" (seen
                // 2026-11-16 with the root floppy).
                Type(machine, "clear; ifconfig eth0 " + GuestIp + " netmask 255.255.255.0 up; route add -net 10.0.2.0 netmask 255.255.255.0 eth0; route add default gw " + GatewayIpText + "; ping -c 3 " + GatewayIpText + "\r");
                string screen = RunUntil(machine, "packets received", 400, log);
                machine.Ethernet.Stop();
                Assert.That(driverScreen, Does.Contain("NE2000 found at 0x300, using IRQ 9"), "the driver found the card. Screen:\n" + driverScreen);
                Assert.That(screen, Does.Contain("3 packets transmitted, 3 packets received"), "all three replies came back. Screen:\n" + screen);
                Assert.That(gateway.EchoReplies, Is.EqualTo(3), "the gateway answered three echo requests");
                Sun4m.Tests.FrameProof.AssertShowsSomething(machine.Video, "slackware33-ne2000-ping-386", 0.005);
                GuestDesktopDriver.DocsPicture(machine, "slackware-3.3", "05-ne2000-ping");
                TestContext.Out.WriteLine(driverScreen);
                TestContext.Out.WriteLine(screen);
            }
            finally
            {
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "retrocore-slackware-ne2000.txt"), log.ToString());
                machine.UnmountHardDisk(0);
                machine.Dispose();
                try { File.Delete(copy); } catch (IOException) { }
            }
        }

        /// <summary>
        /// FreeBSD 2.2.8 from its installed hard disk on the 486 board (CS4031 chipset, AMI BIOS):
        /// the kernel's ed0 driver finds the NE2000 at 300h, IRQ 9, root logs in, and
        /// <c>ping</c> gets three echo replies from the test gateway.
        /// </summary>
        /// <remarks>
        /// <para>The hard disk is <c>unittest-freebsd-2.2.8.img</c>, made by
        /// <c>PcAtOtherOsBootTests.FreeBsd228_OnAmi486Board_InstallsFromTheCd_StartsFromTheHardDisk_AndLogsIn</c>,
        /// whose kernel configuration moved ed0 to the card's port and interrupt; it runs from a
        /// temporary copy, so the kept image is never written. The Minimal set has
        /// <c>ifconfig</c>, <c>route</c> and <c>ping</c>. The card's line is read from the
        /// kernel's start-up messages with <c>dmesg</c>.</para>
        /// </remarks>
        [Test]
        [Explicit("OS network test; needs unittest-freebsd-2.2.8.img in the PC/AT HardDisks folder")]
        public void FreeBsd228_HardDisk_Ne2000_PingsTheTestGateway_OnAmi486Board()
        {
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string image = Path.Combine(media, "HardDisks", PcAtOtherOsBootTests.FreeBsd228Disk);
            Assert.That(File.Exists(image), Is.True, "This test needs " + image + " (made by PcAtOtherOsBootTests.FreeBsd228_OnAmi486Board_InstallsFromTheCd_StartsFromTheHardDisk_AndLogsIn)");
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-freebsd-ne2000-" + System.Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", image);
            File.SetAttributes(copy, FileAttributes.Normal);
            StringBuilder log = new StringBuilder();
            PcAt486Cs4031Machine machine = AmiCs4031Setup.PreparedBoard("1.44", copy);
            try
            {
                GatewayResponder gateway = new GatewayResponder();
                machine.Ethernet.SetBackend(gateway);
                machine.Ethernet.Start();
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True, "mount a copy of the FreeBSD hard disk on IDE unit 0");
                machine.Reset();
                RunUntil(machine, "login:", 8000, log);
                Type(machine, "root\r");
                RunUntil(machine, "myname#", 400, log);
                Type(machine, "clear; dmesg | grep ed0\r");
                string driverScreen = RunUntil(machine, "type NE2000", 400, log);
                Type(machine, "clear; ifconfig ed0 inet " + GuestIp + " netmask 255.255.255.0 up; route add default " + GatewayIpText + "; ping -c 3 " + GatewayIpText + "\r");
                string screen = RunUntil(machine, "packets received", 800, log);
                machine.Ethernet.Stop();
                Assert.That(driverScreen, Does.Contain("ed0 at 0x300-0x31f irq 9 on isa"), "the driver found the card at its port and interrupt. Screen:\n" + driverScreen);
                Assert.That(screen, Does.Contain("3 packets transmitted, 3 packets received"), "all three replies came back. Screen:\n" + screen);
                Assert.That(gateway.EchoReplies, Is.EqualTo(3), "the gateway answered three echo requests");
                Sun4m.Tests.FrameProof.AssertShowsSomething(machine.Video, "freebsd228-ne2000-ping-ami486", 0.005);
                GuestDesktopDriver.DocsPicture(machine, "freebsd-2.2.8", "01-ne2000-ping");
                TestContext.Out.WriteLine(driverScreen);
                TestContext.Out.WriteLine(screen);
            }
            finally
            {
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "retrocore-freebsd-ne2000.txt"), log.ToString());
                machine.UnmountHardDisk(0);
                machine.Dispose();
                try { File.Delete(copy); } catch (IOException) { }
            }
        }

        /// <summary>
        /// ELKS 0.9.2 from its floppy on the 286: the kernel's NE2000 driver set to the card's
        /// port and interrupt in <c>/bootopts</c>, root logs in, <c>net start ne0</c> starts the
        /// TCP/IP program <c>ktcp</c>, and <c>ping</c> is answered by the test gateway.
        /// </summary>
        /// <remarks>
        /// <para>ELKS reads its settings from the text file <c>/bootopts</c> on the floppy when it
        /// starts. On the release image (looked at 2026-11-18) the network lines are all commented
        /// out: <c>#LOCALIP=10.0.2.15</c>, <c>#GATEWAY=10.0.2.2</c>,
        /// <c>#NETMASK=255.255.255.0</c> and <c>#ne0=12,0x300,,0x80</c> (interrupt, port, shared
        /// memory, flags). The card here is on IRQ 2, which the AT wires to IRQ 9, so the in-memory
        /// copy of the floppy gets those four lines switched on with the interrupt set to 9, as a
        /// user would do with an editor. Each line is replaced by one of the same length (a line
        /// break fills the end), so the file keeps its size and the file system is not touched.
        /// The image file itself is only read.</para>
        /// <para><c>/etc/net.cfg</c> takes the address, gateway and mask from those settings and
        /// names <c>ne0</c> as the link; <c>/bin/net start ne0</c> runs <c>ktcp</c> with them.</para>
        /// </remarks>
        [Test]
        [Explicit("OS network test; needs elks-0.9.2-fd1440-minix.img in the PC/AT Disks folder")]
        public void Elks092_Floppy_Ne2000_PingsTheTestGateway_On286()
        {
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt286Machine));
            byte[] floppy = ReadMedia(Path.Combine(media, "Disks", "elks-0.9.2-fd1440-minix.img"));
            ReplaceSameLength(floppy, "#LOCALIP=10.0.2.15", "LOCALIP=" + GuestIp + "\n");
            ReplaceSameLength(floppy, "#GATEWAY=10.0.2.2", "GATEWAY=" + GatewayIpText + "\n");
            ReplaceSameLength(floppy, "#NETMASK=255.255.255.0", "NETMASK=255.255.255.0\n");
            ReplaceSameLength(floppy, "#ne0=12,0x300,,0x80", "ne0=9,0x300,,0x80\n\n");
            StringBuilder log = new StringBuilder();
            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            try
            {
                GatewayResponder gateway = new GatewayResponder();
                machine.Ethernet.SetBackend(gateway);
                machine.Ethernet.Start();
                Assert.That(machine.MountFloppy(0, floppy, "elks-0.9.2-network.img"), Is.True, "mount the ELKS floppy in A:");
                machine.Reset();
                string bootScreen = RunUntil(machine, "login:", 1200, log);
                Type(machine, "root\r");
                RunUntil(machine, "# ", 200, log);
                Type(machine, "clear; net start ne0\r");
                string netScreen = RunUntil(machine, "Starting daemons", 400, log);
                Type(machine, "clear; ping -c 3 " + GatewayIpText + "\r");
                string screen = RunUntil(machine, "packets received", 400, log);
                machine.Ethernet.Stop();
                TestContext.Out.WriteLine(bootScreen);
                TestContext.Out.WriteLine(netScreen);
                TestContext.Out.WriteLine(screen);
                // ktcp prints the station address it read from the card, bytes joined by dots
                // (seen 2026-11-18: "ktcp: /dev/ne0 mac 00.00.1b.cd.6e.44 mtu 1500").
                byte[] mac = machine.Ne2000.StationAddress;
                string macText = mac[0].ToString("x2") + "." + mac[1].ToString("x2") + "." + mac[2].ToString("x2") + "."
                    + mac[3].ToString("x2") + "." + mac[4].ToString("x2") + "." + mac[5].ToString("x2");
                Assert.That(bootScreen, Does.Contain("eth: ne0 at 300, irq 9"), "the kernel's driver took the card at 300h on IRQ 9. Screen:\n" + bootScreen);
                Assert.That(netScreen, Does.Not.Contain("Network start failed"), "ktcp started. Screen:\n" + netScreen);
                Assert.That(netScreen, Does.Contain("/dev/ne0 mac " + macText), "the address in the card's PROM. Screen:\n" + netScreen);
                Assert.That(screen, Does.Contain("3 packets transmitted, 3 packets received"), "all three replies came back. Screen:\n" + screen);
                Assert.That(gateway.EchoReplies, Is.EqualTo(3), "the gateway answered three echo requests");
                Sun4m.Tests.FrameProof.AssertShowsSomething(machine.Video, "elks092-ne2000-ping-286", 0.005);
                GuestDesktopDriver.DocsPicture(machine, "elks-0.9.2", "03-ne2000-ping");
            }
            finally
            {
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "retrocore-elks-ne2000.txt"), log.ToString());
                machine.Dispose();
            }
        }

        /// <summary>
        /// Windows 95 from its installed disk on the 486 board (CS4031 chipset, AMI BIOS): the
        /// NE2000 and TCP/IP added in the Network control panel with the Windows 95 CD in the
        /// drive, the card set to its port and interrupt, the address and gateway typed in,
        /// Windows restarted, and <c>ping</c> answered three times by the test gateway.
        /// </summary>
        /// <remarks>
        /// <para>The machine is driven only through its keyboard (<see cref="GuestDesktopDriver"/>);
        /// every step below was found in one hand-driven session on 2026-11-18, and a frame is
        /// saved after each step to <see cref="Windows95NetworkFolder"/>. A copy of the installed
        /// disk is started, so the kept image is never written.</para>
        /// <para>What Windows 95 does that the steps follow: adding the adapter "Novell/Anthem,
        /// NE2000 Compatible" also adds Client for Microsoft Networks, Client for NetWare
        /// Networks, IPX/SPX and NetBEUI, but not TCP/IP, which is added on its own. The card's
        /// Resources page starts at IRQ 3 and 200h-21Fh; the arrow keys did not change the values
        /// in that session, typing does ("9", then "300 - 31F"). OK first asks for a computer and
        /// workgroup name, then copies the drivers from the CD and asks to restart. After the
        /// restart Windows asks for a network user name and to confirm the (empty) password.</para>
        /// <para>The ping runs in its own window; the proof is the gateway's count of echo
        /// replies it sent, and the frame shows the window.</para>
        /// </remarks>
        [Test]
        [Explicit("OS run of many minutes; needs unittest-windows-95-ami486.img in the PC/AT HardDisks folder and windows-95-oem-a-000-27722.iso in its CD folder")]
        public void Windows95_InstalledDisk_Ne2000_PingsTheTestGateway_OnAmi486Board()
        {
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string disk = Path.Combine(media, "HardDisks", "unittest-windows-95-ami486.img");
            string cd = Path.Combine(media, "CD", "windows-95-oem-a-000-27722.iso");
            Assert.That(File.Exists(disk), Is.True, "This test needs " + disk);
            Assert.That(File.Exists(cd), Is.True, "This test needs " + cd);
            string folder = Windows95NetworkFolder;
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
            Directory.CreateDirectory(folder);
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-win95-ne2000-" + System.Guid.NewGuid().ToString("N") + ".img");
            File.Copy(disk, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", disk);
            File.SetAttributes(copy, FileAttributes.Normal);

            PcAt486Cs4031Machine machine = AmiCs4031Setup.PreparedBoard("1.44", disk);
            machine.ConfigureFromArgs(new[] { "--cdrom=true" });
            IsaJumperSettings settings = machine.Isa.SettingsIn(machine.Isa.SlotOf(machine.Ne2000))!;
            Assert.That(Ne2000Card.BasePort(settings), Is.EqualTo(0x300u), "the default NE2000 is at 300h");
            Assert.That(Ne2000Card.IrqLine(settings), Is.EqualTo(2), "the default NE2000 is on IRQ 2 (IRQ 9 on the AT)");
            GatewayResponder gateway = new GatewayResponder();
            machine.Ethernet.SetBackend(gateway);
            machine.Ethernet.Start();
            GuestDesktopDriver keys = new GuestDesktopDriver(machine, folder, "windows-95/network");
            try
            {
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True, "mount a copy of the Windows 95 disk");
                Assert.That(machine.MountFile("cdrom", 0, cd, true), Is.True, "the Windows 95 CD in the CD-ROM drive");
                machine.Reset();
                keys.Settle(150, 400, 10);
                // The Welcome window of a first start is in front: Escape closes it.
                keys.Key(HostKey.Escape);
                keys.Settle(4, 40);
                keys.Shot("desktop");

                // Start, Run: the Network control panel. Enter is its own key press: typed at the
                // end of the line it was lost in the session.
                keys.CtrlKey(HostKey.Escape);
                keys.Settle(4, 40);
                keys.Type("r");
                keys.Settle(6, 60);
                keys.Type("control netcpl.cpl");
                keys.Settle(2, 20);
                keys.Key(HostKey.Return);
                keys.Settle(30, 300);
                keys.Shot("network");

                // Add, Adapter, Novell/Anthem, NE2000 Compatible.
                keys.Alt('a');
                keys.Settle(10, 100);
                keys.Type("a");
                keys.Settle(4, 40);
                keys.Key(HostKey.Return);
                keys.Settle(20, 300);
                keys.Type("novell");
                keys.Settle(6, 60);
                keys.Key(HostKey.Down);
                keys.Settle(6, 60);
                keys.Key(HostKey.Tab);
                keys.Settle(2, 20);
                keys.Key(HostKey.Down);
                keys.Settle(4, 40);
                keys.Shot("ne2000-compatible");
                keys.Key(HostKey.Return);
                RunPolling(machine, 300);
                keys.Shot("adapter-added");

                // Add, Protocol, Microsoft, TCP/IP.
                keys.Alt('a');
                keys.Settle(10, 100);
                keys.Type("p");
                keys.Settle(4, 40);
                keys.Key(HostKey.Return);
                keys.Settle(20, 300);
                keys.Type("microsoft");
                keys.Settle(6, 60);
                keys.Key(HostKey.Tab);
                keys.Settle(2, 20);
                keys.Type("t");
                keys.Settle(6, 60);
                keys.Shot("tcpip");
                keys.Key(HostKey.Return);
                RunPolling(machine, 300);
                keys.Shot("tcpip-added");

                // TCP/IP, the last line of the list, Properties (Alt+P; Alt+R is Remove).
                keys.Key(HostKey.End);
                keys.Settle(4, 40);
                keys.Alt('p');
                keys.Settle(20, 300);
                // IP Address page: Specify an IP address, the address and the mask.
                keys.Alt('s');
                keys.Settle(4, 40);
                keys.Alt('i');
                keys.Settle(2, 20);
                keys.Type(GuestIp);
                keys.Settle(2, 20);
                keys.Alt('u');
                keys.Settle(2, 20);
                keys.Type("255.255.255.0");
                keys.Settle(4, 40);
                keys.Shot("ip-address");
                // Ctrl+Tab from the last page goes to the first (Bindings); the Gateway page is
                // three further on.
                for (int t = 0; t < 4; t++)
                {
                    keys.CtrlKey(HostKey.Tab);
                    keys.Settle(4, 40);
                }
                keys.Alt('n');
                keys.Settle(2, 20);
                keys.Type(GatewayIpText);
                keys.Settle(2, 20);
                keys.Alt('a');
                keys.Settle(6, 60);
                keys.Shot("gateway");
                keys.Key(HostKey.Return);
                keys.Settle(20, 300);

                // The NE2000 (third line), Properties, the Resources page (two Ctrl+Tabs on).
                keys.Key(HostKey.Home);
                keys.Settle(2, 20);
                keys.Key(HostKey.Down);
                keys.Settle(2, 20);
                keys.Key(HostKey.Down);
                keys.Settle(4, 40);
                keys.Alt('p');
                keys.Settle(20, 300);
                keys.CtrlKey(HostKey.Tab);
                keys.Settle(4, 40);
                keys.CtrlKey(HostKey.Tab);
                keys.Settle(6, 60);
                // The page opens with Configuration type in focus; Tab moves to the interrupt
                // field and then to the I/O field, each with its text selected, so typing
                // replaces it.
                keys.Key(HostKey.Tab);
                keys.Settle(2, 20);
                keys.Type("9");
                keys.Settle(4, 40);
                keys.Key(HostKey.Tab);
                keys.Settle(2, 20);
                keys.Type("300 - 31F");
                keys.Settle(4, 40);
                keys.Key(HostKey.Tab);
                keys.Settle(6, 60);
                keys.Shot("resources");
                keys.Key(HostKey.Return);
                keys.Settle(20, 300);

                // OK: Windows first asks for the computer's name; then the Identification page.
                keys.Key(HostKey.Return);
                RunPolling(machine, 300);
                keys.Shot("name-needed");
                keys.Key(HostKey.Return);
                keys.Settle(10, 100);
                keys.CtrlKey(HostKey.Tab);
                keys.Settle(6, 60);
                keys.Type("RETRO");
                keys.Key(HostKey.Tab);
                keys.Type("WORKGROUP");
                keys.Settle(4, 40);
                keys.Shot("identification");
                keys.Key(HostKey.Return);

                // The drivers come from the CD; the "Copying Files..." box's title bar, at
                // 300,110, is the active blue while it is up (the same box and place as in
                // PcAtWin95SoundBlasterTests).
                int waited = 0;
                while (keys.Pixel(300, 110) != WindowsTitleBlue && waited < 1500)
                {
                    RunPolling(machine, 5);
                    waited += 5;
                }
                Assert.That(keys.Pixel(300, 110), Is.EqualTo(WindowsTitleBlue), "the Copying Files box came up");
                keys.Shot("copying");
                waited = 0;
                while (keys.Pixel(300, 110) == WindowsTitleBlue && waited < 6000)
                {
                    RunPolling(machine, 25);
                    waited += 25;
                }
                TestContext.Progress.WriteLine("copy box gone after about " + waited + " million instructions");
                keys.Settle(10, 300, 4);
                keys.Shot("restart-question");
                // Restart now: Yes.
                keys.Key(HostKey.Return);
                RunPolling(machine, 1200);
                keys.Settle(10, 400, 10);
                keys.Shot("network-password");
                keys.Type("retro");
                keys.Key(HostKey.Return);
                keys.Settle(20, 300);
                keys.Shot("windows-password");
                keys.Key(HostKey.Return);
                keys.Settle(60, 600, 10);
                keys.Shot("desktop-with-network");
                // The Welcome window is up again after the restart: Escape closes it, so it does
                // not cover the ping window in the last frame.
                keys.Key(HostKey.Escape);
                keys.Settle(4, 40);

                // Start, Run: ping.
                int echoesBefore = gateway.EchoReplies;
                keys.CtrlKey(HostKey.Escape);
                keys.Settle(4, 40);
                keys.Type("r");
                keys.Settle(6, 60);
                keys.Type("command /k ping -n 3 " + GatewayIpText);
                keys.Settle(2, 20);
                keys.Key(HostKey.Return);
                int ran = 0;
                while (gateway.EchoReplies - echoesBefore < 3 && ran < 2000)
                {
                    RunPolling(machine, 1);
                    ran++;
                }
                keys.Settle(4, 40);
                keys.Shot("ping");
                machine.Ethernet.Stop();
                TestContext.Out.WriteLine("ARP replies " + gateway.ArpReplies + ", echo replies " + gateway.EchoReplies + ", ping ran " + ran + " million instructions");
                Assert.That(gateway.EchoReplies - echoesBefore, Is.EqualTo(3), "the gateway answered three echo requests from Windows 95's ping");
            }
            finally
            {
                machine.UnmountHardDisk(0);
                machine.Dispose();
                try { File.Delete(copy); } catch (IOException) { }
            }
        }

        // Runs the machine for the given millions of instructions, polling the Ethernet manager
        // after each million, as RunUntil does after each slice.
        private static void RunPolling(PcAtMachineBase machine, int millions)
        {
            for (int m = 0; m < millions; m++)
            {
                machine.Run(1_000_000);
                machine.Ethernet.Poll();
            }
        }

        // Replaces the one place the ASCII text old is in the image with text of the same length;
        // fails the test when old is not there exactly once or the lengths differ.
        private static void ReplaceSameLength(byte[] image, string old, string replacement)
        {
            Assert.That(replacement.Length, Is.EqualTo(old.Length), "\"" + old + "\" and its replacement must have the same length");
            byte[] find = Encoding.ASCII.GetBytes(old);
            int at = -1;
            int count = 0;
            int from = 0;
            while (from <= image.Length - find.Length)
            {
                int hit = image.AsSpan(from).IndexOf(find);
                if (hit < 0)
                {
                    break;
                }
                at = from + hit;
                count++;
                from = at + 1;
            }
            Assert.That(count, Is.EqualTo(1), "\"" + old + "\" must be in the image exactly once");
            Encoding.ASCII.GetBytes(replacement).CopyTo(image, at);
        }

        // A media file's bytes; fails the test, naming the file, when it is not there.
        internal static byte[] ReadMedia(string path)
        {
            Assert.That(File.Exists(path), Is.True, "This test needs " + path);
            return File.ReadAllBytes(path);
        }

        // Runs slice by slice until the text is on the screen, polling the Ethernet manager after
        // each slice; fails with the screen when it does not come. Every new screen goes in the log.
        internal static string RunUntil(PcAtMachineBase machine, string text, int slices, StringBuilder log)
        {
            string screen = string.Empty;
            string last = string.Empty;
            for (int s = 0; s < slices; s++)
            {
                machine.Run(Slice);
                machine.Ethernet.Poll();
                screen = ReadTextPage(machine);
                if (screen != last)
                {
                    log.Append("---- slice ").Append(s).Append(" waiting for \"").Append(text).Append("\"\n").Append(screen);
                    last = screen;
                }
                if (screen.Contains(text))
                {
                    return screen;
                }
            }
            Assert.Fail("\"" + text + "\" did not appear on the screen in " + slices + " slices of " + Slice + " instructions. Screen:\n" + screen + "\nLog:\n" + log);
            return screen;
        }

        // Types the keys one at a time, 200 000 instructions apart, as a person types: the
        // keyboard holds only 16 bytes, so a whole line at once would lose its end.
        internal static void Type(PcAtMachineBase machine, string keys)
        {
            for (int k = 0; k < keys.Length; k++)
            {
                ((IInputMachine)machine).TextInput(keys[k]);
                machine.Run(200_000);
                machine.Ethernet.Poll();
            }
        }

        // The 80x25 text page as the card shows it.
        private static string ReadTextPage(PcAtMachineBase machine)
        {
            StringBuilder sb = new StringBuilder(25 * 81);
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    byte ch = machine.Video.PeekTextCharacter(row, col);
                    sb.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : ' ');
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }
    }
}
