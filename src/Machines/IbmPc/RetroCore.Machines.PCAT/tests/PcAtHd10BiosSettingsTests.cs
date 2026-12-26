//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The 486 CS4031 board with the 10 MB hard disk <c>unittest-hd10.img</c> and PC-DOS 3.30: what the
    /// AMI BIOS does when its saved settings match the disks, and when they do not.
    /// </summary>
    /// <remarks>
    /// Written 2026-11-18 for "DRIVE NOT READY ERROR" (src/docs/
    /// pcat-cs4031-hd10-drive-not-ready-analysis.md).
    /// </remarks>
    [TestFixture]
    public class PcAtHd10BiosSettingsTests
    {
        /// <summary>
        /// unittest-hd10.img is drive type 1 (306 x 4 x 17). With Hard Disk C: set to type 1 and Floppy
        /// Drive A: to 360 KB in the BIOS setup, the board starts PC-DOS 3.30 from the hard disk
        /// and reaches the <c>C&gt;</c> prompt.
        /// </summary>
        [Test]
        [Explicit("BIOS setup and a DOS boot, runs for minutes; needs unittest-hd10.img in the PC/AT HardDisks folder")]
        public void AmiBios_Hd10_WithType1And360Floppy_BootsPcDosToTheCPrompt()
        {
            string image = Hd10Image();
            PcAt486Cs4031Machine machine = AmiCs4031Setup.PreparedBoard("360", image);
            Assert.That(machine.Rtc.ReadRegisterDirect(0x10) >> 4, Is.EqualTo(1), "the setup saved Floppy Drive A: as 360 KB");

            string copy = CopyOf(image);
            try
            {
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True, "mount a copy of unittest-hd10.img as C:");
                // The test machines run with no coin cell, so the CMOS is the machine's own and the
                // mount writes the type; PreparedBoard's unmount had cleared it (PcAtTestAssemblySetup).
                Assert.That(machine.Rtc.ReadRegisterDirect(0x12) >> 4, Is.EqualTo(1), "Hard Disk C: is type 1");
                machine.Reset();
                string screen = AmiCs4031Setup.RunUntil(machine, "Enter new date", 300);
                TestContext.Progress.WriteLine("after the restart:\n" + screen);
                Assert.That(screen.Contains("Hard Disk C: Type  : 1 "), Is.True, "the BIOS names type 1. Screen:\n" + screen);
                Assert.That(screen.Contains("Enter new date"), Is.True, "DOS starts from C: and asks for the date. Screen:\n" + screen);

                // Enter keeps the date, Enter keeps the time.
                AmiCs4031Setup.PressAndRunUntil(machine, RetroCore.Abstractions.Input.HostKey.Return, "Enter new time", 50);
                screen = AmiCs4031Setup.PressAndRunUntil(machine, RetroCore.Abstractions.Input.HostKey.Return, "C>", 100);
                TestContext.Progress.WriteLine("after date and time:\n" + screen);
                Assert.That(screen.Contains("C>"), Is.True, "the PC-DOS prompt on C:. Screen:\n" + screen);
            }
            finally
            {
                machine.UnmountHardDisk(0);
                TryDelete(copy);
            }
        }

        /// <summary>
        /// The same disk with the BIOS setup saying Hard Disk C: is type 32 (1024 x 15 x 17) and
        /// Floppy Drive A: is 1.44 MB, A: empty: the power-on test stops with "C: drive error",
        /// and after F1 the BIOS reads the hard disk's first sector and starts DOS, which then
        /// loads the wrong sectors and never reaches its date prompt.
        /// </summary>
        /// <remarks>
        /// <para>Measured 2026-11-18 (Diagnose_Hd10_WithSavedCmos_TraceTheBoot): the AMI BIOS
        /// verifies cylinder 1022, head 14, sectors 17 down to 1 (INT 13h AH=04h, the end of a
        /// type-32 drive) and gets status 04h, sector not found, for every one, so it shows
        /// "C: drive error". It does not set CMOS 0Eh bit 3, so after F1 its boot code still
        /// tries C:. Cylinder 0 reads the same under both shapes, so the master boot record and
        /// the DOS boot sector load; DOS's boot sector then reads cylinder 1 under the BIOS's 15
        /// heads, which on a 4-head disk is another place, and the start stops there. A real
        /// board with a real 306 x 4 x 17 drive set up as type 32 does the same; the fix is to
        /// set the right type in the BIOS setup.</para>
        /// <para>"DRIVE NOT READY ERROR" is not shown here: it needs A: to answer 80h (no
        /// diskette) AND the hard disk to be skipped, which this board does when the power-on
        /// test found NO drive (CMOS 0Eh bit 3, "HDD controller failure"), measured with the
        /// same diagnostic with nothing mounted.</para>
        /// </remarks>
        [Test]
        [Explicit("BIOS setup and a failed boot, runs for minutes; needs unittest-hd10.img in the PC/AT HardDisks folder")]
        public void AmiBios_Hd10_WithType32And144Floppy_FailsWithCDriveError_AndDosNeverStarts()
        {
            string image = Hd10Image();
            string copy = CopyOf(image);
            PcAt486Cs4031Machine machine = AmiCs4031Setup.NewBoard();
            try
            {
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True, "mount a copy of unittest-hd10.img as C:");
                string screen = AmiCs4031Setup.SetDrivesAndRestart(machine, "1.44", 32, "Press <F1> to RESUME", 300);
                TestContext.Progress.WriteLine("after the setup restart:\n" + screen);
                Assert.That(screen.Contains("C: drive error"), Is.True, "the power-on test fails the drive. Screen:\n" + screen);
                Assert.That(screen.Contains("Press <F1> to RESUME"), Is.True, "and waits for F1. Screen:\n" + screen);
                Assert.That(machine.Rtc.ReadRegisterDirect(0x0E) & 0x08, Is.EqualTo(0), "CMOS 0Eh bit 3 stays clear: the drive answered");

                screen = AmiCs4031Setup.PressAndRunUntil(machine, RetroCore.Abstractions.Input.HostKey.F1, "Enter new date", 200);
                TestContext.Progress.WriteLine("after F1:\n" + screen);
                Assert.That(screen.Contains("Hard Disk C: Type  : 32"), Is.True, "the BIOS names type 32. Screen:\n" + screen);
                Assert.That(screen.Contains("Enter new date"), Is.False, "DOS must not start: it reads cylinder 1 at the wrong place. Screen:\n" + screen);
                Assert.That(screen.Contains("DRIVE NOT READY"), Is.False, "the hard disk was tried, so no diskette message. Screen:\n" + screen);
            }
            finally
            {
                machine.UnmountHardDisk(0);
                TryDelete(copy);
            }
        }

        // unittest-hd10.img in the PC/AT HardDisks folder; the test fails, naming the folder, when it is not there.
        private static string Hd10Image()
        {
            string folder = Path.Combine(RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks");
            string image = Path.Combine(folder, "unittest-hd10.img");
            Assert.That(File.Exists(image), Is.True, "The PC-DOS hard disk image unittest-hd10.img must be in the folder " + folder);
            return image;
        }

        // A temporary copy of a disk image, so the kept image is never written.
        private static string CopyOf(string image)
        {
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-hd10-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", image);
            File.SetAttributes(copy, FileAttributes.Normal);
            return copy;
        }

        private static void TryDelete(string path)
        {
            try { File.Delete(path); } catch (IOException) { }
        }

        /// <summary>
        /// Diagnostic: the board started as the app starts it, with a saved CMOS file, unittest-hd10.img
        /// as C: and pcdos330.img in A:. Writes every INT 13h call with its answer, every
        /// floppy controller and IDE port access and every CMOS 0Eh access to a log.
        /// </summary>
        /// <remarks>
        /// The run setting <c>TraceFolder</c> names a folder holding copies of
        /// <c>cmos-pcat486-cs4031.bin</c>, <c>unittest-hd10.img</c> and <c>pcdos330.img</c>; the log is
        /// written there as <c>hd10-trace.txt</c>. Use copies: the run writes the CMOS file back
        /// when the machine stops.
        /// </remarks>
        [Test]
        [Explicit("diagnostic; needs the run setting TraceFolder with a saved CMOS and the two disk images")]
        public void Diagnose_Hd10_WithSavedCmos_TraceTheBoot()
        {
            string folder = TestContext.Parameters["TraceFolder"] ?? string.Empty;
            Assert.That(Directory.Exists(folder), Is.True, "the run setting TraceFolder must name a folder: '" + folder + "'");
            PcAt486Cs4031Machine machine = AmiCs4031Setup.NewBoard();
            machine.NvramDirectoryOverride = folder;
            Assert.That(machine.LoadNonVolatileMemory(), Is.GreaterThan(0), "the saved CMOS in " + folder);
            // The run setting TraceHardDisk=none leaves C: empty.
            if (TestContext.Parameters["TraceHardDisk"] != "none")
            {
                Assert.That(machine.MountHardDiskFile(0, Path.Combine(folder, "unittest-hd10.img")), Is.True, "mount unittest-hd10.img");
            }
            // The run setting TraceFloppy=none leaves A: empty.
            if (TestContext.Parameters["TraceFloppy"] != "none")
            {
                Assert.That(machine.MountFloppy(0, File.ReadAllBytes(Path.Combine(folder, "pcdos330.img")), "pcdos330.img"), Is.True, "mount pcdos330.img");
            }
            machine.Reset();

            StringBuilder log = new StringBuilder();
            long executed = 0;
            int cmosIndex = -1;
            ushort lastPort = 0;
            byte lastValue = 0;
            bool lastWrite = false;
            int repeats = 0;
            int lines = 0;
            const int MaxLines = 40000;
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (lines > MaxLines) return;
                bool fdc = port >= 0x3F2 && port <= 0x3F7;
                bool ide = (port >= 0x1F1 && port <= 0x1F7) || port == 0x3F6;
                bool cmos = port == 0x71 && (cmosIndex == 0x0E || (cmosIndex >= 0x10 && cmosIndex <= 0x14) || cmosIndex == 0x19);
                if (port == 0x70 && isWrite)
                {
                    cmosIndex = value & 0x7F;
                }
                if (!fdc && !ide && !cmos) return;
                if (port == lastPort && value == lastValue && isWrite == lastWrite)
                {
                    repeats++;
                    return;
                }
                if (repeats > 0)
                {
                    log.Append("        (same ").Append(repeats).Append(" more times)\n");
                    repeats = 0;
                }
                lastPort = port;
                lastValue = value;
                lastWrite = isWrite;
                RetroCore.CPU.Intelx86.CpuState8086 st = machine.Cpu80x86.Registers.State;
                log.Append(executed.ToString().PadLeft(10)).Append(' ')
                   .Append(isWrite ? "OUT " : "IN  ").Append(port.ToString("X3"))
                   .Append(cmos ? "[" + cmosIndex.ToString("X2") + "]" : string.Empty)
                   .Append(isWrite ? " <= " : " => ").Append(value.ToString("X2"))
                   .Append("  @").Append(st.CS.ToString("X4")).Append(':').Append(st.InstructionStartEip.ToString("X4")).Append('\n');
                lines++;
            };

            // INT 13h, 18h and 19h: the call, and (when the run is stepping) the answer.
            ushort returnCs = 0;
            uint returnIp = 0;
            bool pending = false;
            bool stepping = true;
            machine.Cpu80x86.OnSoftwareInterrupt = vector =>
            {
                if (vector != 0x13 && vector != 0x18 && vector != 0x19) return false;
                RetroCore.CPU.Intelx86.CpuState8086 st = machine.Cpu80x86.Registers.State;
                log.Append(executed.ToString().PadLeft(10)).Append(" INT ").Append(vector.ToString("X2"))
                   .Append(" AX=").Append(st.AX.ToString("X4")).Append(" BX=").Append(st.BX.ToString("X4"))
                   .Append(" CX=").Append(st.CX.ToString("X4")).Append(" DX=").Append(st.DX.ToString("X4"))
                   .Append(" ES=").Append(st.ES.ToString("X4"))
                   .Append("  from ").Append(st.CS.ToString("X4")).Append(':').Append(st.InstructionStartEip.ToString("X4")).Append('\n');
                lines++;
                if (vector == 0x13)
                {
                    returnCs = st.CS;
                    returnIp = st.EIP;
                    pending = true;
                    stepping = true;
                }
                return false;
            };

            string screen = string.Empty;
            int f1Presses = 0;
            for (long step = 0; step < 400_000_000 && lines < MaxLines;)
            {
                if (!stepping)
                {
                    executed += machine.Run(10_000);
                    step += 10_000;
                }
                else
                {
                    executed += machine.Run(1);
                    step++;
                }
                if (pending)
                {
                    RetroCore.CPU.Intelx86.CpuState8086 st = machine.Cpu80x86.Registers.State;
                    if (st.CS == returnCs && st.EIP == returnIp)
                    {
                        pending = false;
                        log.Append(executed.ToString().PadLeft(10)).Append("   return AX=").Append(st.AX.ToString("X4"))
                           .Append(" CF=").Append((st.EFLAGS & 1) != 0 ? 1 : 0).Append('\n');
                        lines++;
                    }
                }
                if (step % 5_000_000 < (stepping ? 1 : 10_000))
                {
                    screen = AmiCs4031Setup.ReadScreen(machine);
                    if (screen.Contains("Insert BOOT diskette") || screen.Contains("Enter new date") || screen.Contains("C>"))
                    {
                        break;
                    }
                    // A power-on error stops at "Press <F1> to RESUME"; F1 goes on, as a person would.
                    if (screen.Contains("Press <F1> to RESUME") && f1Presses < 2)
                    {
                        f1Presses++;
                        log.Append(executed.ToString().PadLeft(10)).Append(" ---- F1 pressed; CMOS 0Eh = ")
                           .Append(machine.Rtc.ReadRegisterDirect(0x0E).ToString("X2")).Append(", screen:\n").Append(screen);
                        RetroCore.Machines.Base.IInputMachine input = machine;
                        input.KeyDown(RetroCore.Abstractions.Input.HostKey.F1);
                        executed += machine.Run(200_000);
                        input.KeyUp(RetroCore.Abstractions.Input.HostKey.F1);
                    }
                }
            }
            log.Append("CMOS 0Eh at the end: ").Append(machine.Rtc.ReadRegisterDirect(0x0E).ToString("X2")).Append('\n');
            log.Append("screen:\n").Append(AmiCs4031Setup.ReadScreen(machine));
            string path = Path.Combine(folder, "hd10-trace.txt");
            File.WriteAllText(path, log.ToString());
            TestContext.Out.WriteLine("log: " + path);
        }
    }
}
