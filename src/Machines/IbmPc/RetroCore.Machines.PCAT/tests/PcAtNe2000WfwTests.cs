//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.RiscV.Tests;
using NUnit.Framework;
using RetroCore.Testing;
using RetroCore.Buses.Isa;
using RetroCore.Devices.Isa;
using RetroCore.Media.DiskFiles;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Windows for Workgroups 3.11 on the default NE2000 (300h, IRQ 2 on the card, IRQ 9 on the
    /// AT): Setup from its eight disks, Microsoft TCP/IP-32 added, and a ping of the test gateway.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class PcAtNe2000WfwTests
    {
        /// <summary>
        /// Gets the folder the frames of a run go to (in the temp folder).
        /// </summary>
        public static string OutputFolder => Path.Combine(Path.GetTempPath(), "retrocore-wfw-ne2000");

        /// <summary>
        /// Installs Windows for Workgroups 3.11 on a copy of the MS-DOS 6.22 disk, adds TCP/IP-32
        /// on the NE2000 and pings the test gateway from an MS-DOS Prompt under Windows.
        /// </summary>
        /// <remarks>
        /// <para><b>Media.</b> The eight setup disks <c>wfw-3.11-disk1.img</c> .. <c>disk8.img</c>
        /// in the PC/AT Disks folder, and the TCP/IP-32 3.11b files in the Network folder's
        /// <c>ms-tcpip32-3.11b</c> (where they came from: the <c>SOURCE.txt</c> files beside them).
        /// The test copies all of them onto the copy of <c>unittest-msdos-6.22-ami486.img</c>, into
        /// C:\WFW and C:\TCPIP, so Setup never asks for a disk.</para>
        /// <para><b>Setup.</b> Express Setup finds the NE2000 at 300h by itself and offers IRQ 3;
        /// the IRQ list holds 2-5, so "2" is typed (the card's IRQ 2 is the AT's IRQ 9), and the
        /// warning that IRQ 2 may be in use is answered No (keep it). The tutorial is left with
        /// Escape. Setup then restarts the machine; DOS runs <c>net start</c>.</para>
        /// <para><b>TCP/IP-32.</b> Network Setup (<c>winsetup /z</c>), Drivers, Add Protocol,
        /// Unlisted or Updated Protocol, from C:\TCPIP. The TCP/IP box: address 10.0.2.15; the mask
        /// fills itself in (255.0.0.0 for a 10.x address); the gateway is left empty, as 10.0.2.2
        /// is inside that network. Setup then restarts the machine again.</para>
        /// <para><b>Ping.</b> TCP/IP-32 is a Windows driver: <c>ping</c> at the DOS prompt before
        /// Windows says "Unable to contact IP driver". It runs in an MS-DOS Prompt started from
        /// File, Run. The proof is the screen's reply lines and the gateway's own count of the
        /// echo replies it sent.</para>
        /// </remarks>
        [Test]
        [Explicit("OS install and network run of about 15 minutes; needs unittest-msdos-6.22-ami486.img in the PC/AT HardDisks folder, wfw-3.11-disk1..8.img in its Disks folder and the ms-tcpip32-3.11b folder in its Network folder")]
        public void Wfw311_SetupAndTcpIp32_Ne2000_PingsTheTestGateway_OnAmi486Board()
        {
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string dos = Path.Combine(media, "HardDisks", "unittest-msdos-6.22-ami486.img");
            string tcp = Path.Combine(media, "Network", "ms-tcpip32-3.11b");
            Assert.That(File.Exists(dos), Is.True, "This test needs " + dos);
            Assert.That(Directory.Exists(tcp), Is.True, "This test needs " + tcp);
            List<DiskImageFileToAdd> files = new List<DiskImageFileToAdd>();
            for (int d = 1; d <= 8; d++)
            {
                AddFloppyFiles(Path.Combine(media, "Disks", "wfw-3.11-disk" + d + ".img"), "\\WFW", files);
            }
            string[] names = Directory.GetFiles(tcp);
            for (int i = 0; i < names.Length; i++)
            {
                string name = Path.GetFileName(names[i]).ToUpperInvariant();
                if (name != "SOURCE.TXT")
                {
                    files.Add(new DiskImageFileToAdd("\\TCPIP\\" + name, File.ReadAllBytes(names[i])));
                }
            }
            string folder = OutputFolder;
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
            Directory.CreateDirectory(folder);
            string copy = Path.Combine(folder, "wfw.img");
            DiskImageFiles.CopyWithFiles(dos, copy, 0, files);
            File.SetAttributes(copy, FileAttributes.Normal);

            PcAt486Cs4031Machine machine = AmiCs4031Setup.PreparedBoard("1.44", dos);
            IsaJumperSettings settings = machine.Isa.SettingsIn(machine.Isa.SlotOf(machine.Ne2000))!;
            Assert.That(Ne2000Card.BasePort(settings), Is.EqualTo(0x300u), "the default NE2000 is at 300h");
            Assert.That(Ne2000Card.IrqLine(settings), Is.EqualTo(2), "the default NE2000 is on IRQ 2 (IRQ 9 on the AT)");
            GatewayResponder gateway = new GatewayResponder();
            machine.Ethernet.SetBackend(gateway);
            machine.Ethernet.Start();
            GuestDesktopDriver keys = new GuestDesktopDriver(machine, folder);
            StringBuilder log = new StringBuilder();
            try
            {
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True, "mount the copy of the DOS disk");
                machine.Reset();
                string screen = AmiCs4031Setup.RunUntil(machine, "C:\\>", 400);

                // Setup's DOS part: Enter to set up now, Enter for Express Setup; it copies the
                // files until Windows starts its own part.
                keys.Type("cd \\wfw\r");
                keys.Type("setup\r");
                for (int i = 0; i < 400 && !screen.Contains("3.11 starts."); i++)
                {
                    Run(machine, 5);
                    string now = AmiCs4031Setup.ReadScreen(machine);
                    if (now != screen)
                    {
                        screen = now;
                        log.Append("---- step ").Append(i).Append('\n').Append(screen);
                        if (screen.Contains("To set up Windows for Workgroups 3.11 now") || screen.Contains("Express Setup"))
                        {
                            keys.Type("\r");
                        }
                    }
                }
                Assert.That(screen, Does.Contain("3.11 starts."), "Setup's DOS part ran to the end");

                // Setup's Windows part: the user name, its confirmation, the printer page.
                keys.Settle(100, 600, 10);
                keys.Shot("name");
                keys.Type("RETRO");
                keys.Key(HostKey.Return);
                keys.Settle(10, 200, 4);
                keys.Key(HostKey.Return);
                Run(machine, 1400);
                keys.Shot("printer");
                keys.Key(HostKey.Return);
                Run(machine, 100);
                // Network Setup: the NE2000 found at 300h; its IRQ set to 2 and kept.
                keys.Shot("network-setup");
                keys.Key(HostKey.Return);
                Run(machine, 100);
                keys.Key(HostKey.Return);
                Run(machine, 50);
                keys.Key(HostKey.Return);
                Run(machine, 50);
                keys.Type("2");
                Run(machine, 20);
                keys.Shot("irq2");
                keys.Key(HostKey.Return);
                Run(machine, 50);
                keys.Shot("irq2-in-use");
                keys.Type("n");
                Run(machine, 150);
                keys.Shot("names");
                keys.Key(HostKey.Return);
                Run(machine, 1200);
                for (int i = 0; i < 2; i++)
                {
                    keys.Shot("enter" + i);
                    keys.Key(HostKey.Return);
                    Run(machine, 200);
                }
                Run(machine, 200);
                keys.Shot("tutorial");
                keys.Key(HostKey.Escape);
                Run(machine, 100);
                keys.Type("y");
                Run(machine, 200);
                keys.Shot("setup-done");
                keys.Key(HostKey.Return);
                Run(machine, 300);
                screen = AmiCs4031Setup.RunUntil(machine, "C:\\>", 600);
                log.Append("---- after setup\n").Append(screen);
                Assert.That(screen, Does.Contain("The command completed successfully."), "net start after Setup's restart");

                // Windows, the network logon (empty password, no password list), Network Setup.
                StartWindows(machine, keys);
                keys.Alt('f');
                Run(machine, 10);
                keys.Type("r");
                Run(machine, 20);
                keys.Type("winsetup /z");
                keys.Key(HostKey.Return);
                Run(machine, 150);
                keys.Alt('d');
                Run(machine, 100);
                keys.Alt('p');
                Run(machine, 100);
                // Unlisted or Updated Protocol is the top line of the list.
                for (int i = 0; i < 6; i++)
                {
                    keys.Key(HostKey.Up);
                }
                Run(machine, 20);
                keys.Key(HostKey.Return);
                Run(machine, 60);
                // The disk path box starts as A:\.
                for (int i = 0; i < 12; i++)
                {
                    keys.Key(HostKey.Back);
                }
                keys.Type("C:\\TCPIP");
                keys.Key(HostKey.Return);
                Run(machine, 100);
                keys.Shot("unlisted");
                keys.Key(HostKey.Return);
                Run(machine, 150);
                keys.Shot("tcpip-added");
                GuestDesktopDriver.DocsPicture(machine, "windows-3.11", "03-wfw-tcpip32-added");
                // Close, then Network Setup's OK: the files are copied and the TCP/IP box opens.
                keys.Key(HostKey.Return);
                Run(machine, 150);
                keys.Key(HostKey.Return);
                Run(machine, 300);
                keys.Alt('i');
                Run(machine, 5);
                keys.Type("10.0.2.15");
                // The mask fills itself in (255.0.0.0 for a 10.x address). The gateway is left
                // empty: 10.0.2.2 is inside that network, so the ping needs none.
                Run(machine, 30);
                keys.Shot("tcpip-settings");
                GuestDesktopDriver.DocsPicture(machine, "windows-3.11", "04-wfw-tcpip32-settings");
                keys.Key(HostKey.Return);
                Run(machine, 300);
                // The note that SYSTEM.INI and PROTOCOL.INI changed, then Restart Computer.
                keys.Shot("ini-changed");
                keys.Key(HostKey.Return);
                Run(machine, 300);
                keys.Shot("restart");
                keys.Key(HostKey.Return);
                Run(machine, 300);
                screen = AmiCs4031Setup.RunUntil(machine, "C:\\>", 900);
                log.Append("---- after TCP/IP\n").Append(screen);

                // Windows again, an MS-DOS Prompt (File, Run, command), the ping.
                StartWindows(machine, keys);
                keys.Alt('f');
                Run(machine, 10);
                keys.Type("r");
                Run(machine, 20);
                keys.Type("command");
                keys.Key(HostKey.Return);
                Run(machine, 300);
                keys.Type("ping 10.0.2.2\r");
                Run(machine, 400);
                screen = AmiCs4031Setup.ReadScreen(machine);
                log.Append("---- ping\n").Append(screen);
                keys.Shot("ping");
                GuestDesktopDriver.DocsPicture(machine, "windows-3.11", "05-wfw-ne2000-ping");
                Assert.That(screen, Does.Contain("Reply from 10.0.2.2"), "the ping's replies on the screen");
                Assert.That(gateway.EchoReplies, Is.GreaterThanOrEqualTo(3), "echo replies the gateway sent");
            }
            finally
            {
                File.WriteAllText(Path.Combine(folder, "log.txt"), log.ToString());
                OsTestReport.Current?.Log(Path.Combine(folder, "log.txt"), "log.txt, written by the test");
                machine.Ethernet.Stop();
                machine.UnmountHardDisk(0);
                machine.Dispose();
            }
        }

        // Starts Windows from the DOS prompt and passes its network logon: the empty password,
        // and No to making a password list.
        private static void StartWindows(PcAtMachineBase machine, GuestDesktopDriver keys)
        {
            keys.Type("win\r");
            Run(machine, 500);
            keys.Key(HostKey.Return);
            Run(machine, 60);
            keys.Type("n");
            Run(machine, 300);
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

        // Every file of a FAT floppy image, under the folder.
        private static void AddFloppyFiles(string image, string target, List<DiskImageFileToAdd> files)
        {
            Assert.That(File.Exists(image), Is.True, "This test needs " + image);
            using DiskImageFiles fat = DiskImageFiles.Open(image, false, null);
            IReadOnlyList<DiskImageEntry> entries = fat.List("\\");
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].IsFolder)
                {
                    continue;
                }
                files.Add(new DiskImageFileToAdd(target + "\\" + entries[i].Name, fat.ReadFile("\\" + entries[i].Name)));
            }
        }
    }
}
