//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// What OS/2 Warp 3 does on the AMI 486 board when it is told to restart the machine.
    /// </summary>
    /// <remarks>
    /// <para>Seen 11 November 2026 in the visible window: OK in the install's last box ("Select
    /// OK to shutdown now") gave one beep and nothing else; the machine never restarted. The
    /// disk it left boots to the finished desktop, so the shutdown wrote everything; only the
    /// restart failed.</para>
    /// <para>Ctrl+Alt+Del on the running desktop asks the OS/2 kernel for the same restart. This
    /// boots a copy of the installed disk to the desktop, presses Ctrl+Alt+Del, and logs every
    /// port access from then on with the code address. Frames are saved as PNGs in the temp
    /// folder; the log is retrocore-os2shutdown.txt in the temp folder.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class PcAtOs2ShutdownDiagnosticTests
    {
        /// <summary>
        /// Boots the installed OS/2 disk to the desktop, presses Ctrl+Alt+Del, and logs what follows.
        /// </summary>
        [Test]
        [Explicit("OS boot, runs for minutes; needs unittest-os2-warp3.img, the disk the OS/2 Warp 3 install left, in the PC/AT HardDisks folder")]
        public void Os2Warp3_Desktop_CtrlAltDelRestartsTheMachine()
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", "unittest-os2-warp3.img");
            PcAtMachineBase machine = AmiCs4031Setup.PreparedBoard("1.44", image);
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-os-os2shutdown-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", image);
            File.SetAttributes(copy, FileAttributes.Normal);
            StringBuilder log = new StringBuilder();
            string logPath = Path.Combine(Path.GetTempPath(), "retrocore-os2shutdown.txt");
            try
            {
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True, "mount a copy of " + image + " as C:");
                machine.Reset();

                long total = 0;
                bool logging = false;
                const int RingSize = 30000;
                string[] ring = new string[RingSize];
                long ringCount = 0;
                string lastLine = string.Empty;
                int repeats = 0;
                int[] readCount = new int[0x10000];
                int[] writeCount = new int[0x10000];
                machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
                {
                    if (!logging)
                    {
                        return;
                    }
                    if (isWrite) writeCount[port]++;
                    else readCount[port]++;
                    // The disk data ports carry whole sectors: counted, not listed.
                    if (port == 0x1F0 || port == 0x170)
                    {
                        return;
                    }
                    ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
                    string line = (isWrite ? "OUT " : "IN  ") + port.ToString("X4") + (isWrite ? " <= " : " => ") + value.ToString("X2")
                        + " @" + st.CS.ToString("X4") + ":" + st.EIP.ToString("X8");
                    if (line == lastLine)
                    {
                        repeats++;
                        return;
                    }
                    if (repeats > 0)
                    {
                        ring[ringCount % RingSize] = "    (the line above " + repeats + " more times)";
                        ringCount++;
                        repeats = 0;
                    }
                    ring[ringCount % RingSize] = line + " instr " + total;
                    ringCount++;
                    lastLine = line;
                };

                // The installed disk reaches the desktop (LaunchPad drawn) by about 500 million
                // instructions; give it three times that to settle.
                for (int chunk = 0; chunk < 150; chunk++)
                {
                    total += machine.Run(10_000_000);
                }
                Save(machine, "retrocore-os2shutdown-desktop.png");

                logging = true;
                long pressAt = total;
                IInputMachine input = machine;
                input.KeyDown(HostKey.LeftCtrl);
                total += machine.Run(200_000);
                input.KeyDown(HostKey.LeftAlt);
                total += machine.Run(200_000);
                input.KeyDown(HostKey.Delete);
                total += machine.Run(2_000_000);
                input.KeyUp(HostKey.Delete);
                total += machine.Run(200_000);
                input.KeyUp(HostKey.LeftAlt);
                total += machine.Run(200_000);
                input.KeyUp(HostKey.LeftCtrl);
                StringBuilder trail = new StringBuilder();
                for (int chunk = 0; chunk < 60; chunk++)
                {
                    total += machine.Run(10_000_000);
                    ref RetroCore.CPU.Intelx86.CpuState8086 at = ref machine.Cpu80x86.Registers.State;
                    trail.Append(at.CS.ToString("X4")).Append(':').Append(at.EIP.ToString("X8")).Append(' ');
                    if (chunk % 5 == 4)
                    {
                        Save(machine, "retrocore-os2shutdown-after-" + (chunk / 5).ToString("D2") + ".png");
                    }
                }
                log.Append("Ctrl+Alt+Del at instr ").Append(pressAt).Append(", end at ").Append(total).Append('\n');
                log.Append("CS:EIP every 10M after the press: ").Append(trail).Append('\n');
                log.Append("port accesses after the press (port: reads/writes):");
                for (int port = 0; port < 0x10000; port++)
                {
                    if (readCount[port] != 0 || writeCount[port] != 0)
                    {
                        log.Append(' ').Append(port.ToString("X4")).Append(':').Append(readCount[port]).Append('/').Append(writeCount[port]);
                    }
                }
                log.Append("\n\nevery port access after the press (data ports left out):\n");
                long first = ringCount > RingSize ? ringCount - RingSize : 0;
                for (long i = first; i < ringCount; i++)
                {
                    log.Append(ring[i % RingSize]).Append('\n');
                }
            }
            finally
            {
                File.WriteAllText(logPath, log.ToString());
                machine.UnmountHardDisk(0);
                try { File.Delete(copy); } catch (IOException) { }
            }
        }

        /// <summary>
        /// Boots a copy of the installed OS/2 disk with a STARTUP.CMD that runs the install's own
        /// shutdown program, and logs every way the shutdown and restart can go.
        /// </summary>
        /// <remarks>
        /// <para>The install's last box ("Select OK to shutdown now") ended in one beep and no restart.
        /// The install leaves its shutdown program on the disk, C:\OS2\INSTALL\SHUTDOWN.EXE ("OS/2 WPS
        /// Shutdown (c) IBM 1994"); STARTUP.CMD runs it at the next boot. (SETBOOT /B, the other way
        /// to ask for a restart, answers "Boot Manager is not installed." on this disk.)</para>
        /// <para>Measured 2026-11-11 with the full desktop running: the shutdown completes and OS/2
        /// shows "Shutdown has completed. It is now safe to turn off your computer, or restart the
        /// system by pressing Ctrl+Alt+Del." (from about 250 million instructions on); nothing writes
        /// a reset to port 64h or 92h and the speaker is never switched on (port 61h bits 0 and 1 stay
        /// clear). SHUTDOWN.EXE has no restart code of its own, so that is the expected end.</para>
        /// <para>Logged from
        /// the boot on: every write to the 8042 command port 64h, to port 92h, to the CMOS index and
        /// data ports (the shutdown byte is CMOS 0Fh), every speaker write to port 61h and to timer
        /// channel 2 (42h, 43h), each with its code address; CS:EIP every 10 million instructions;
        /// and a PNG every 50 million (retrocore-os2shutdownexe-NN.png). The log is
        /// retrocore-os2shutdownexe.txt in the temp folder.</para>
        /// </remarks>
        [Test]
        [Explicit("OS boot, runs for minutes; needs unittest-os2-warp3.img, the disk the OS/2 Warp 3 install left, in the PC/AT HardDisks folder")]
        public void Os2Warp3_InstallShutdownProgram_ShutsDownAndRestarts()
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", "unittest-os2-warp3.img");
            PcAtMachineBase machine = AmiCs4031Setup.PreparedBoard("1.44", image);
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-os-os2shutdownexe-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", image);
            File.SetAttributes(copy, FileAttributes.Normal);
            // START /PM runs it as its own desktop program, the way INSTALL.EXE starts it, and EXIT
            // closes the script's window. Run straight from the script, the shutdown stopped at
            // "This session may contain an active program" for the script's own window.
            // SHUTDOWN.EXE takes no argument: its main program opens a desktop connection and a
            // message queue and passes both to Workplace Shell entry 149 (read from its code).
            // Started at once, while the desktop is still being built, that showed nothing and
            // did nothing (measured), so the script first lists the whole disk to let the desktop
            // come up.
            AddRootFile(copy, "STARTUP CMD", Encoding.ASCII.GetBytes("DIR C:\\ /S >NUL\r\nDIR C:\\ /S >NUL\r\nSTART /PM C:\\OS2\\INSTALL\\SHUTDOWN.EXE\r\nEXIT\r\n"));
            RunAndLog(machine, image, copy, "retrocore-os2shutdownexe");
        }

        /// <summary>
        /// Boots a copy of the installed OS/2 disk with the install's shutdown program started in
        /// place of the Workplace Shell desktop, and logs every way the shutdown and restart can go.
        /// </summary>
        /// <remarks>
        /// <para>The install's last box comes up on the Maintenance Desktop, not on the Workplace
        /// Shell desktop, and that is where OK beeped. CONFIG.SYS names the program OS/2 starts as
        /// its desktop in SET RUNWORKPLACE; this copy names C:\OS2\INSTALL\SHUTDOWN.EXE there, so the
        /// shutdown call runs with Presentation Manager up and no Workplace Shell. The log and PNGs
        /// are retrocore-os2shutdownnowps*.* in the temp folder, the same content as the test above.</para>
        /// <para>Measured 2026-11-11: the shutdown completes here too. From about 180 million
        /// instructions the frame is the same "Shutdown has completed" screen as with the full
        /// desktop, pixel for pixel; no reset write to 64h or 92h and no speaker switched on. The
        /// install's beep is not reproduced this way.</para>
        /// </remarks>
        [Test]
        [Explicit("OS boot, runs for minutes; needs unittest-os2-warp3.img, the disk the OS/2 Warp 3 install left, in the PC/AT HardDisks folder")]
        public void Os2Warp3_ShutdownProgramWithoutWorkplaceShell()
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", "unittest-os2-warp3.img");
            PcAtMachineBase machine = AmiCs4031Setup.PreparedBoard("1.44", image);
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-os-os2shutdownnowps-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", image);
            File.SetAttributes(copy, FileAttributes.Normal);
            ReplaceInRootFile(copy, "CONFIG  SYS", "SET RUNWORKPLACE=C:\\OS2\\PMSHELL.EXE", "SET RUNWORKPLACE=C:\\OS2\\INSTALL\\SHUTDOWN.EXE");
            RunAndLog(machine, image, copy, "retrocore-os2shutdownnowps");
        }

        // Boots the prepared disk copy for 3 billion instructions and logs the reset, CMOS and
        // speaker ports, CS:EIP every 10 million and PNG frames, under the given temp-file name.
        // Deletes the copy at the end.
        private static void RunAndLog(PcAtMachineBase machine, string image, string copy, string name)
        {
            StringBuilder log = new StringBuilder();
            string logPath = Path.Combine(Path.GetTempPath(), name + ".txt");
            try
            {
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True, "mount a copy of " + image + " as C:");
                machine.Reset();

                long total = 0;
                int lines = 0;
                machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
                {
                    bool wanted = isWrite && (port == 0x64 || port == 0x92 || port == 0x70 || port == 0x71 || port == 0x61 || port == 0x42 || port == 0x43);
                    wanted |= !isWrite && port == 0x92;
                    if (!wanted || lines >= 40000)
                    {
                        return;
                    }
                    lines++;
                    ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
                    log.Append(isWrite ? "OUT " : "IN  ").Append(port.ToString("X4")).Append(isWrite ? " <= " : " => ").Append(value.ToString("X2"))
                        .Append(" @").Append(st.CS.ToString("X4")).Append(':').Append(st.EIP.ToString("X8"))
                        .Append(" CR0=").Append(st.CR0.ToString("X8")).Append(" instr ").Append(total).Append('\n');
                };

                StringBuilder trail = new StringBuilder();
                for (int chunk = 0; chunk < 300; chunk++)
                {
                    total += machine.Run(10_000_000);
                    ref RetroCore.CPU.Intelx86.CpuState8086 at = ref machine.Cpu80x86.Registers.State;
                    trail.Append(chunk).Append(' ').Append(at.CS.ToString("X4")).Append(':').Append(at.EIP.ToString("X8"))
                        .Append(at.Halted ? " halted" : string.Empty).Append(" state ").Append(machine.RunState).Append('\n');
                    // Every 10 million while the shutdown runs (about 100 to 400 million), then every 50.
                    if ((chunk >= 10 && chunk < 40) || chunk % 5 == 4)
                    {
                        Save(machine, name + "-" + chunk.ToString("D3") + ".png");
                    }
                }
                log.Insert(0, "CS:EIP every 10M instructions:\n" + trail + "\nport log:\n");
            }
            finally
            {
                File.WriteAllText(logPath, log.ToString());
                machine.UnmountHardDisk(0);
                try { File.Delete(copy); } catch (IOException) { }
            }
        }

        // Replaces one piece of text in a file in the root folder of the first FAT16 partition of
        // a disk image. The new content must fit in the clusters the file already has; the size in
        // the folder entry is updated. Only for preparing a test disk.
        internal static void ReplaceInRootFile(string imagePath, string name83, string oldText, string newText)
        {
            using FileStream disk = new FileStream(imagePath, FileMode.Open, FileAccess.ReadWrite);
            byte[] mbr = new byte[512];
            disk.ReadExactly(mbr, 0, 512);
            Assert.That(mbr[0x1C2], Is.EqualTo(0x06).Or.EqualTo(0x04), "first partition is FAT16");
            long partition = BitConverter.ToUInt32(mbr, 0x1C6) * 512L;
            byte[] boot = new byte[512];
            disk.Position = partition;
            disk.ReadExactly(boot, 0, 512);
            int bytesPerSector = BitConverter.ToUInt16(boot, 11);
            int clusterBytes = boot[13] * bytesPerSector;
            long fatStart = partition + (long)BitConverter.ToUInt16(boot, 14) * bytesPerSector;
            int rootEntries = BitConverter.ToUInt16(boot, 17);
            byte[] fat = new byte[BitConverter.ToUInt16(boot, 22) * bytesPerSector];
            disk.Position = fatStart;
            disk.ReadExactly(fat, 0, fat.Length);
            long rootStart = fatStart + (long)boot[16] * fat.Length;
            long dataStart = rootStart + rootEntries * 32L;
            byte[] root = new byte[rootEntries * 32];
            disk.Position = rootStart;
            disk.ReadExactly(root, 0, root.Length);

            int slot = -1;
            for (int i = 0; i < rootEntries && slot < 0; i++)
            {
                // Skip the volume label (attribute bit 3): on this disk it is also called OS2.
                if ((root[i * 32 + 11] & 0x08) == 0 && Encoding.ASCII.GetString(root, i * 32, 11) == name83)
                {
                    slot = i;
                }
            }
            Assert.That(slot, Is.GreaterThanOrEqualTo(0), name83 + " is in the root folder");
            int size = (int)BitConverter.ToUInt32(root, slot * 32 + 28);

            // Read the whole cluster chain.
            int[] chain = new int[fat.Length / 2];
            int count = 0;
            for (int cluster = BitConverter.ToUInt16(root, slot * 32 + 26); cluster >= 2 && cluster < 0xFFF8; cluster = BitConverter.ToUInt16(fat, cluster * 2))
            {
                chain[count++] = cluster;
            }
            byte[] content = new byte[count * clusterBytes];
            for (int i = 0; i < count; i++)
            {
                disk.Position = dataStart + (long)(chain[i] - 2) * clusterBytes;
                disk.ReadExactly(content, i * clusterBytes, clusterBytes);
            }

            string text = Encoding.ASCII.GetString(content, 0, size);
            int at = text.IndexOf(oldText, StringComparison.Ordinal);
            Assert.That(at, Is.GreaterThanOrEqualTo(0), "'" + oldText + "' is in " + name83);
            byte[] replaced = Encoding.ASCII.GetBytes(text.Substring(0, at) + newText + text.Substring(at + oldText.Length));
            Assert.That(replaced.Length, Is.LessThanOrEqualTo(content.Length), "the new text fits in the clusters " + name83 + " has");

            Array.Clear(content);
            Array.Copy(replaced, content, replaced.Length);
            for (int i = 0; i < count; i++)
            {
                disk.Position = dataStart + (long)(chain[i] - 2) * clusterBytes;
                disk.Write(content, i * clusterBytes, clusterBytes);
            }
            BitConverter.GetBytes((uint)replaced.Length).CopyTo(root, slot * 32 + 28);
            disk.Position = rootStart + (long)slot * 32;
            disk.Write(root, slot * 32, 32);
        }

        // Adds a file to the root folder of the first FAT16 partition of a disk image. The file
        // must fit in one cluster. Both FAT copies are updated. Only for preparing a test disk.
        internal static void AddRootFile(string imagePath, string name83, byte[] content)
        {
            using FileStream disk = new FileStream(imagePath, FileMode.Open, FileAccess.ReadWrite);
            byte[] mbr = new byte[512];
            disk.ReadExactly(mbr, 0, 512);
            Assert.That(mbr[0x1C2], Is.EqualTo(0x06).Or.EqualTo(0x04), "first partition is FAT16");
            long partition = BitConverter.ToUInt32(mbr, 0x1C6) * 512L;
            byte[] boot = new byte[512];
            disk.Position = partition;
            disk.ReadExactly(boot, 0, 512);
            int bytesPerSector = BitConverter.ToUInt16(boot, 11);
            int sectorsPerCluster = boot[13];
            int reserved = BitConverter.ToUInt16(boot, 14);
            int fats = boot[16];
            int rootEntries = BitConverter.ToUInt16(boot, 17);
            int fatSectors = BitConverter.ToUInt16(boot, 22);
            int clusterBytes = sectorsPerCluster * bytesPerSector;
            Assert.That(content.Length, Is.LessThanOrEqualTo(clusterBytes), "the file fits in one cluster");

            long fatStart = partition + (long)reserved * bytesPerSector;
            byte[] fat = new byte[fatSectors * bytesPerSector];
            disk.Position = fatStart;
            disk.ReadExactly(fat, 0, fat.Length);
            int free = -1;
            for (int cluster = 2; cluster < fat.Length / 2; cluster++)
            {
                if (BitConverter.ToUInt16(fat, cluster * 2) == 0)
                {
                    free = cluster;
                    break;
                }
            }
            Assert.That(free, Is.GreaterThan(0), "a free cluster");
            fat[free * 2] = 0xFF;
            fat[free * 2 + 1] = 0xFF;
            for (int copyIndex = 0; copyIndex < fats; copyIndex++)
            {
                disk.Position = fatStart + (long)copyIndex * fat.Length;
                disk.Write(fat, 0, fat.Length);
            }

            long rootStart = fatStart + (long)fats * fat.Length;
            byte[] root = new byte[rootEntries * 32];
            disk.Position = rootStart;
            disk.ReadExactly(root, 0, root.Length);
            int slot = -1;
            for (int i = 0; i < rootEntries; i++)
            {
                if (root[i * 32] == 0x00 || root[i * 32] == 0xE5)
                {
                    slot = i;
                    break;
                }
            }
            Assert.That(slot, Is.GreaterThanOrEqualTo(0), "a free root folder entry");
            byte[] entry = new byte[32];
            byte[] nameBytes = Encoding.ASCII.GetBytes(name83);
            Array.Copy(nameBytes, entry, 11);
            entry[11] = 0x20;
            entry[26] = (byte)free;
            entry[27] = (byte)(free >> 8);
            BitConverter.GetBytes((uint)content.Length).CopyTo(entry, 28);
            disk.Position = rootStart + (long)slot * 32;
            disk.Write(entry, 0, 32);

            long dataStart = rootStart + root.Length;
            byte[] cluster0 = new byte[clusterBytes];
            Array.Copy(content, cluster0, content.Length);
            disk.Position = dataStart + (long)(free - 2) * clusterBytes;
            disk.Write(cluster0, 0, cluster0.Length);
        }

        // Writes the current frame as a PNG in the temp folder.
        private static void Save(PcAtMachineBase machine, string name)
        {
            uint[]? frame = machine.Video.GetDisplayBuffer();
            if (frame == null)
            {
                return;
            }
            int width = machine.Video.Capabilities.Width;
            int height = machine.Video.Capabilities.Height;
            uint[] copy = new uint[width * height];
            Array.Copy(frame, copy, copy.Length);
            RetroCore.Machines.Sun4m.Tests.FrameProof.WritePng(Path.Combine(Path.GetTempPath(), name), copy, width, height);
        }
    }
}
