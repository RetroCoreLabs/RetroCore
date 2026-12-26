//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.RiscV.Tests;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// OS/2 Warp Connect networking on the NE2000: MPTS (IBM's network adapter and protocol
    /// support) from the Warp Connect CD, the NE2000 driver and TCP/IP, then a ping of the test
    /// gateway.
    /// </summary>
    /// <remarks>
    /// The OS/2 Warp 3 disk the earlier install left (<c>unittest-os2-warp3.img</c>) is copied, and MPTS
    /// is installed on that copy from the Warp Connect CD with IBM's own unattended way: its
    /// <c>MPTS /R:</c> response file, in the same form the CD's own client scripts write
    /// (<c>GRPWARE\CLIENTS\INSTLAPS.CMD</c>). Warp Connect is Warp 3 with these network parts
    /// added, so the result is the network part of a Warp Connect install. The frames go to the
    /// temp folder <see cref="OutputFolder"/>.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class PcAtNe2000Os2Tests
    {
        /// <summary>
        /// Gets the folder the frames of a run go to (in the temp folder).
        /// </summary>
        public static string OutputFolder => Path.Combine(Path.GetTempPath(), "retrocore-os2-ne2000");

        /// <summary>
        /// MPTS from the Warp Connect CD with the NE2000 (300h, IRQ 9) and TCP/IP bound to it;
        /// after the restart, <c>ifconfig</c> gives the card 10.0.2.15 and <c>ping</c> gets
        /// replies from the test gateway 10.0.2.2.
        /// </summary>
        /// <remarks>
        /// <para><b>First start.</b> STARTUP.CMD runs <c>MPTS /E:PROD</c> with the response file
        /// NET.RSP: the NE2000 section from the CD's <c>IBMNE200.NIF</c> (driver NE2000.OS2,
        /// I/O base 300h, IRQ 9) and the TCP/IP section bound to it. MPTS copies IBMCOM and
        /// MPTN and changes CONFIG.SYS; then the machine is reset.</para>
        /// <para><b>Second start.</b> STARTUP.CMD sets the address and pings four times, the
        /// output to C:\PING.TXT and the window.</para>
        /// </remarks>
        [Test]
        [Explicit("OS install and network run of many minutes; needs unittest-os2-warp3.img in the PC/AT HardDisks folder and ibm-os2-warp-connect-version-3.iso in its CD folder")]
        public void Os2WarpConnect_MptsNe2000AndTcpIp_PingsTheTestGateway_OnAmi486Board()
        {
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string disk = Path.Combine(media, "HardDisks", "unittest-os2-warp3.img");
            string cd = Path.Combine(media, "CD", "os2-warp-connect-3.iso");
            Assert.That(File.Exists(disk), Is.True, "This test needs " + disk);
            Assert.That(File.Exists(cd), Is.True, "This test needs " + cd);

            string folder = OutputFolder;
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
            Directory.CreateDirectory(folder);
            string copy = Path.Combine(folder, "os2.img");
            File.Copy(disk, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", disk);
            File.SetAttributes(copy, FileAttributes.Normal);
            PcAtOs2ShutdownDiagnosticTests.AddRootFile(copy, "NET     RSP", Encoding.ASCII.GetBytes(
                "INST_SECTION = (\r\n  UPGRADE_LEVEL = SAME\r\n  INSTALL = PRODUCT\r\n)\r\n\r\n" +
                "PROT_SECTION = (\r\n  NIF = TCPIP.NIF\r\n  SECTION_NAME = TCPIP_NIF\r\n  DRIVERNAME = TCPIP$\r\n  BINDINGS = IBMNE200_NIF\r\n)\r\n\r\n" +
                "PROT_SECTION = (\r\n  NIF = IBMNE200.NIF\r\n  SECTION_NAME = IBMNE200_NIF\r\n  DRIVERNAME = NE2000E$\r\n  IOADDRESS = 0x300\r\n  INTERRUPT = 9\r\n)\r\n"));
            // The TCP/IP kit's response file, in the form of the CD's GRPWARE\TABLES\TCPAPPS.RSP:
            // only the base applications, the address set at install.
            PcAtOs2ShutdownDiagnosticTests.AddRootFile(copy, "TCP     RSP", Encoding.ASCII.GetBytes(
                "INSTALL_WPS=N\r\nIPADDR=10.0.2.15\r\nNETMASK=255.0.0.0\r\nHOSTNAME=os2\r\nCONFIGURE_TCP=Y\r\nATTENDED=N\r\n" +
                "TARGET_PATH=C:\\TCPIP\r\n\r\nINSTALL_TITLE = TCP/IP for OS/2 Client\r\n\r\n" +
                "INSTALL_NAME = BASE 8.48   1 4 \"Client Kit\"  Base TCP/IP Applications\r\n\r\nEXEC = BASE call clntxt\r\n"));
            PcAtOs2ShutdownDiagnosticTests.AddRootFile(copy, "STARTUP CMD", Encoding.ASCII.GetBytes(
                // The marker file makes the second start take the ping branch.
                "IF EXIST C:\\NETDONE GOTO PING\r\n" +
                "ECHO DONE>C:\\NETDONE\r\n" +
                "D:\r\nCD \\CID\\IMG\\LAPS\r\n" +
                "MPTS /E:PROD /S:D:\\CID\\IMG\\LAPS /T:C: /TU:C: /L1:C:\\MPTS.LOG /R:C:\\NET.RSP\r\n" +
                // TCP/IP 3.0's base kit, unattended, as the CD's own client scripts call it
                // (GRPWARE\TABLES\DEFAULT.LCL: install /b- /s: /l1: /r:). MPTS alone has no
                // TCP/IP stack ("INETWAIT: Unable to access INET shared segment").
                "D:\\CID\\IMG\\TCPAPPS\\INSTALL /B- /S:D:\\CID\\IMG\\TCPAPPS /L1:C:\\TCP.LOG /R:C:\\TCP.RSP\r\n" +
                "C:\r\nEXIT\r\n" +
                ":PING\r\n" +
                // INETWAIT waits until the TCP/IP stack is up (MPTSTART.CMD uses it the same way).
                // Every output goes to C:\NETLOG.TXT too: the first-start tutorial covers the window.
                "C:\\MPTN\\BIN\\INETWAIT >>C:\\NETLOG.TXT 2>&1\r\n" +
                "TYPE C:\\IBMCOM\\LANTRAN.LOG >>C:\\NETLOG.TXT\r\n" +
                "C:\\MPTN\\BIN\\IFCONFIG LAN0 10.0.2.15 NETMASK 255.0.0.0 >>C:\\NETLOG.TXT 2>&1\r\n" +
                "C:\\MPTN\\BIN\\IFCONFIG LAN0 >>C:\\NETLOG.TXT 2>&1\r\n" +
                "C:\\MPTN\\BIN\\PING 10.0.2.2 56 4 >>C:\\NETLOG.TXT 2>&1\r\n" +
                "TYPE C:\\NETLOG.TXT\r\n"));
            // The ATAPI filter, as in the Cirrus test: the disk's CONFIG.SYS leaves it out.
            PcAtOs2ShutdownDiagnosticTests.ReplaceInRootFile(copy, "CONFIG  SYS", "BASEDEV=IBM1S506.ADD\r\n", "BASEDEV=IBM1S506.ADD\r\nBASEDEV=IBMIDECD.FLT\r\n");

            PcAt486Cs4031Machine machine = AmiCs4031Setup.PreparedBoard("1.44", disk);
            machine.ConfigureFromArgs(new[] { "--cdrom=true" });
            GatewayResponder gateway = new GatewayResponder();
            machine.Ethernet.SetBackend(gateway);
            machine.Ethernet.Start();
            GuestDesktopDriver keys = new GuestDesktopDriver(machine, folder, null);
            try
            {
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True, "mount the copy of the OS/2 disk");
                Assert.That(machine.MountFile("cdrom", 0, cd, true), Is.True, "the Warp Connect CD in the CD-ROM drive");
                machine.Reset();
                for (int i = 0; i < 24; i++)
                {
                    Run(machine, 250);
                    keys.Shot("install-" + i);
                }
                // MPTS has written its files and CONFIG.SYS by now (measured: its log says
                // "MPTS is configured" 14 s of guest time after the start). SETBOOT /B from the
                // CD did not restart the machine in the first run; the test presses the reset
                // button instead, as a person would after an install.
                machine.Reset();
                for (int i = 0; i < 12; i++)
                {
                    Run(machine, 250);
                    keys.Shot("ping-" + i);
                    if (gateway.EchoReplies >= 4)
                    {
                        Run(machine, 100);
                        break;
                    }
                }
                keys.Shot("ping");
                GuestDesktopDriver.DocsPicture(machine, "os2-warp3", "05-warp-connect-ne2000-ping");
                TestContext.Out.WriteLine("ARP replies " + gateway.ArpReplies + ", echo replies " + gateway.EchoReplies);
                Assert.That(gateway.EchoReplies, Is.GreaterThanOrEqualTo(4), "echo replies the gateway sent");
            }
            finally
            {
                machine.Ethernet.Stop();
                machine.UnmountHardDisk(0);
                machine.Dispose();
            }
        }

        // Runs the machine for the given millions of instructions, polling the Ethernet manager
        // after each million.
        private static void Run(PcAtMachineBase machine, int millions)
        {
            for (int m = 0; m < millions; m++)
            {
                machine.Run(1_000_000);
                machine.Ethernet.Poll();
            }
        }
    }
}
