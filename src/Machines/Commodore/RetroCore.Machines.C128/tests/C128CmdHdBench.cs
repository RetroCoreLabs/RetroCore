//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// The bench the CMD HD tests on the C128 stand on: a C128, a real-ROM 1571 as device 8 with a
// copy of CMD's utilities disk, and the CMD HD (real boot ROM, SCSI disk file) on the same
// serial bus. It types on the C128 keyboard, waits for texts on the screen, writes every step
// with a picture into the test report, and when a step does not come it fails saying where
// both processors are, what the drive's SCSI disk was last asked and what was last on the
// serial bus.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

using NUnit.Framework;

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines.OperatorPanel;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.IEC;
using RetroCore.Devices.IEC;
using RetroCore.Devices.IEC.Lle;
using RetroCore.Devices.SCSI;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// A C128 with a real-ROM 1571 (CMD utilities disk) and a CMD HD on one serial bus, for the
    /// long CMD HD tests. One bench is one temporary folder with one hard disk file; the
    /// machines on it can be powered off and on again any number of times.
    /// </summary>
    internal sealed class C128CmdHdBench : IDisposable
    {
        // ── Fields ──

        private string _tempFolder = string.Empty;
        private string _toolsDisk = string.Empty;
        private string _toolsDiskSource = string.Empty;
        private byte[] _floppyRom = Array.Empty<byte>();
        private string _hdFile = string.Empty;
        private byte[] _hdRom = Array.Empty<byte>();
        private C128Machine _machine = null!;
        private CmdHdDrive? _hd;
        private readonly List<string> _scsiLog = new List<string>();
        private readonly List<string> _busLog = new List<string>();
        private readonly IecBusSniffer _sniffer = new IecBusSniffer();
        private readonly byte[] _message = new byte[MessageBytesKept];
        private int _messageLength;
        private int _messageTotal;
        private string _messageHead = string.Empty;

        // ── Constants ──

        private const string ToolsDiskFolder = "CMDHD";

        private const string ToolsDiskFile = "cmd-hard.d64";

        private const string HdRomFile = "cmd_hd_bootrom_v280.bin";

        private const int HdRomFileSize = 0x8000;

        // PAL C128: host clock ticks a second, and one frame (312 lines of 63 cycles).
        private const long TicksPerSecond = 985248;

        private const int FrameTicks = 312 * 63;

        private const int InstructionsPerSlice = 2000;

        // How many lines of the SCSI and serial bus logs go into a failure text.
        private const int LogTail = 24;

        private const int MessageBytesKept = 24;

        // Emulated seconds between two writes of progress.txt during a long step.
        private const int ProgressSeconds = 15;

        // HD-TOOLS: emulated seconds given to the program after a key that changes a choice
        // without changing a text this bench could wait for.
        private const int ChoiceSeconds = 3;

        // Emulated seconds the drive gets to read its DOS from the disk and start it
        // (measured: under 25), and then to read its partition table.
        private const int DosStartSeconds = 60;

        private const int DosSettleSeconds = 5;

        /// <summary>Name of partition 1 made by <see cref="MakePartitions"/> (native, 256 blocks).</summary>
        public const string NativeName = "NATIVE1";

        /// <summary>Name of partition 2 made by <see cref="MakePartitions"/> (1581 emulation, the default).</summary>
        public const string Emulation1581Name = "EMU1581";

        // ── Constructors ──

        /// <summary>
        /// Finds the ROMs and the utilities disk (a missing one fails the test) and makes the
        /// temporary folder with a copy of the utilities disk and a blank HD-20 disk file.
        /// Nothing is powered on yet.
        /// </summary>
        public C128CmdHdBench()
        {
            _sniffer.OnCommand += OnBusCommand;
            _sniffer.OnData += OnBusData;
            PrepareFiles();
        }
        // ── Properties ──

        /// <summary>The C128 that is powered on now.</summary>
        public C128Machine Machine => _machine;

        /// <summary>The CMD HD that is powered on now.</summary>
        public CmdHdDrive Hd => _hd!;

        private long Ticks => _machine.DeviceScheduler!.CurrentTick;

        // ── Public methods ──

        // Power off and on of everything: a new C128, a new 1571 with the utilities disk copy,
        // and a new CMD HD on the same hard disk file. Called again in a test, it is the
        // "switch both off and on" step: nothing but the two disk files lives through it.
        public void PowerOn(DriveStart start)
        {
            PowerOff();
            _scsiLog.Clear();
            _busLog.Clear();

            // The C128 ROMs through the shared test lookup (a missing ROM fails the test there).
            _machine = C128TestSupport.BuildBootMachine()!;
            _machine.RealRomDriveAttach.StartWithZ80 = false;
            _machine.RealRomDriveAttach.TurnKernalTrapOff = true;
            _machine.RealRomDriveAttach.WireBurst = true;
            _machine.RealRomDriveAttach.ResetMachine = false;

            // Both drives are attached by their kind, as a host does it, with the ROM bytes
            // the shared test lookup found handed over in the options.
            IecDeviceOptions floppyOptions = new IecDeviceOptions();
            floppyOptions.RomBytes = _floppyRom;
            Assert.That(_machine.AttachIecDevice(8, IecDeviceFactory.KindLle1571, floppyOptions), Is.True, "the real-ROM 1571 attaches as device 8");
            Lle1571Drive? floppy = _machine.BurstLleDrive as Lle1571Drive;
            Assert.That(floppy != null && floppy.HasRom, Is.True, "the real-ROM 1571 at device 8 has its ROM");
            IStorageMountable mount = _machine;
            Assert.That(mount.MountFile("drive", 0, _toolsDisk, readOnly: false), Is.True, "the copy of the utilities disk mounts in device 8");

            // A C128 with one floppy drive and the hard disk, as in the manual's set-up. A new
            // machine has nothing on 9, 10 and 11, so SWAP 9 does not put two drives on 9.
            IIecBusMachine iec = _machine;

            _hd = AttachHardDisk(_machine, _hdRom, _hdFile);
            Assert.That(_machine.KernalTrapEnabled, Is.False, "the KERNAL talks to the drives over the bus");
            Hd.SetClockStart(new DateTime(1993, 3, 1, 8, 15, 30));
            Hd.ScsiDisk.OnCommand += OnScsiCommand;

            _machine.ConfigureFromArgs(new[] { "--column=40" });
            _machine.Reset();
            _machine.ApplyRunSpeed(1.0, fullSpeed: true);

            switch (start)
            {
                case DriveStart.Install:
                    Press(Hd, "install");
                    break;
                case DriveStart.Configuration:
                    Press(Hd, "configure");
                    break;
                default:
                    break;
            }

            _sniffer.Reset();
            _machine.IecBus.AttachMonitor(_sniffer);
            OsTestReport.Current?.Note("Power on: new C128, 1571 and CMD HD (" + start.ToString() + " start) on the same disk files.");
        }

        /// <summary>
        /// Attaches a CMD HD as a user does it: by its kind on number 9, and then its disk file into the
        /// drive slot. The number is only its place in the machine's list; the drive answers as 30 from its
        /// boot ROM or as the number stored on its disk.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <param name="rom">The boot ROM.</param>
        /// <param name="file">The disk file.</param>
        /// <returns>The drive.</returns>
        public static CmdHdDrive AttachHardDisk(C128Machine machine, byte[] rom, string file)
        {
            IecDeviceOptions options = new IecDeviceOptions();
            options.RomBytes = rom;
            Assert.That(machine.AttachIecDevice(9, IecDeviceFactory.KindCmdHd, options), Is.True, "the CMD HD attaches by its kind");
            IStorageMountable mount = machine;
            Assert.That(mount.MountFile("drive", 1, file, readOnly: false), Is.True, mount.MediaProblem("drive", 1, file));
            Assert.That(machine.CmdHardDrive, Is.Not.Null, "the machine hands out no CMD HD after the attach");
            return machine.CmdHardDrive!;
        }

        /// <summary>Presses a button on the front of the drive, as the window and the command do.</summary>
        /// <param name="drive">The drive.</param>
        /// <param name="button">The name of the button.</param>
        public static void Press(CmdHdDrive drive, string button)
        {
            OperatorKey? key = OperatorPanels.FindKey(drive.FrontPanel, button);
            Assert.That(key, Is.Not.Null, "the drive has no button '" + button + "'");
            key!.Press(null);
        }

        /// <summary>
        /// Power off: the hard disk file is closed. The C128 and the drives are simply dropped;
        /// the next <see cref="PowerOn"/> makes new ones.
        /// </summary>
        public void PowerOff()
        {
            // Disposing the machine closes the hard disk file (C128Machine.Dispose).
            if (_hd != null)
            {
                _machine.Dispose();
                _hd = null;
            }
        }

        /// <summary>Powers off and copies the hard disk file to another file.</summary>
        /// <param name="path">The file to write (replaced when it is there).</param>
        public void KeepDisk(string path)
        {
            PowerOff();
            File.Copy(_hdFile, path, overwrite: true);
        }

        /// <summary>Powers off and replaces the hard disk file with a copy of another file.</summary>
        /// <param name="path">A hard disk file kept with <see cref="KeepDisk"/>.</param>
        public void UseDisk(string path)
        {
            PowerOff();
            File.Copy(path, _hdFile, overwrite: true);
        }

        /// <summary>
        /// Runs HD-TOOLS.128 from the utilities disk and makes two partitions: 1, a native one
        /// of 256 blocks named NATIVE1, and 2, a 1581 emulation one named EMU1581, which is
        /// made the default. The drive must have the system on its disk and have been powered
        /// on in configuration mode (manual page A-2). Ends at HD-TOOLS' last text, "PRESS THE
        /// RESET BUTTON ON THE HD".
        /// </summary>
        /// <remarks>
        /// The keys are those HD-TOOLS V1.12 asks for on its screens: a digit picks from the
        /// menu, + and - step through a choice, RETURN takes it. The partition types come in
        /// the order NATV, 1541, 1571, 1581 (seen on the screen of this program), so three
        /// times + from the first gives 1581.
        /// </remarks>
        public void MakePartitions()
        {
            Step("power on, 40 columns", "READY.", 20);
            Type("RUN\"HD-TOOLS.128\"\r");
            Step("RUN\"HD-TOOLS.128\"", "PROTECT SWITCH AGAIN", 300);
            Type("\r");
            Step("a key at the configuration mode text", "FOR SELECTION", 60);

            // Partition 1: native, 256 blocks.
            Type("4");
            Step("4: create a new partition", "TO ACCEPT", 120);
            Type("\r");
            RunSeconds(ChoiceSeconds);
            Type("\r");
            RunSeconds(ChoiceSeconds);
            Type("\r");
            RunSeconds(ChoiceSeconds);
            Type(NativeName + "\r");
            Step("RETURN three times (number 1, type NATV, 256 blocks), then the name " + NativeName, "WRITE NEW TABLE TO HD", 30);
            Type("Y");
            Step("Y: write the table", "PRESS ANY KEY TO CONTINUE", 120);
            Type("\r");
            Step("a key", "FOR SELECTION", 60);

            // Partition 2: 1581 emulation (its size is fixed: 3200 blocks).
            Type("4");
            Step("4: create a new partition", "TO ACCEPT", 120);
            Type("\r");
            RunSeconds(ChoiceSeconds);
            Type("+");
            RunSeconds(ChoiceSeconds);
            Type("+");
            RunSeconds(ChoiceSeconds);
            Type("+");
            Step("RETURN (number 2), then + three times", "1581", 20);
            Type("\r");
            RunSeconds(ChoiceSeconds);
            Type(Emulation1581Name + "\r");
            Step("RETURN (type 1581), then the name " + Emulation1581Name, "WRITE NEW TABLE TO HD", 30);
            Type("Y");
            Step("Y: write the table", "PRESS ANY KEY TO CONTINUE", 120);
            Type("\r");
            Step("a key", "FOR SELECTION", 60);

            // The default partition: from 1 to 2.
            Type("2");
            Step("2: change default partition", "CHANGE DEFAULT VALUE", 120);
            Type("Y");
            Step("Y", "TO ACCEPT", 30);
            Type("+");
            Step("+", "DEFAULT PARTITION IS   2", 20);
            Type("\r");
            Step("RETURN", "WRITE NEW DEFAULT TO HD", 30);
            Type("Y");
            Step("Y: write the default", "PRESS ANY KEY TO CONTINUE", 120);
            Type("\r");
            Step("a key", "FOR SELECTION", 60);

            // The table as HD-TOOLS reads it back from the drive.
            Type("3");
            Step("3: view current partition table", "TO EXIT", 300);
            string table = ScreenText();
            Assert.That(table, Does.Contain(NativeName).And.Contain("256").And.Contain("NATV"), "partition 1 is not in the table HD-TOOLS shows.\n" + table);
            Assert.That(table, Does.Contain(Emulation1581Name).And.Contain("3200").And.Contain("1581"), "partition 2 is not in the table HD-TOOLS shows.\n" + table);
            Type("\r");
            Step("RETURN", "FOR SELECTION", 60);
            Type("6");
            Step("6: return to BASIC", "PRESS THE RESET BUTTON ON THE HD", 60);
        }

        /// <summary>
        /// After a normal power on: waits for the C128's READY and for the drive to have
        /// switched its boot ROM out, which it does when it starts the DOS it read from the
        /// disk. Fails when the drive stays in its boot ROM.
        /// </summary>
        public void WaitForDos()
        {
            Step("power on, 40 columns", "READY.", 20);
            long deadline = Ticks + (DosStartSeconds * TicksPerSecond);
            while (Hd.RomSwitchedIn && Ticks < deadline)
            {
                RunTicks(10 * FrameTicks);
            }
            // The DOS reads the partition table after it starts (sixteen one-sector reads
            // seen on the SCSI bus); give it that time before the first command.
            RunSeconds(DosSettleSeconds);
            string state = "drive CPU at $" + Hd.ProgramCounter.ToString("X4", CultureInfo.InvariantCulture)
                + (Hd.RomSwitchedIn ? ", boot ROM still switched in" : ", boot ROM switched out (the DOS runs from RAM)");
            OsTestReport.Current?.Note("CMD HD after power on: " + state);
            Assert.That(Hd.RomSwitchedIn, Is.False, "The drive did not start a DOS from the disk: " + state + "\n" + Where());
        }

        /// <summary>
        /// Clears the C128 screen (SCNCLR), types one BASIC line and waits for the READY that
        /// follows it. The cleared screen makes sure the texts looked at afterwards are from
        /// this command and not from an earlier one. The line must fit on one screen line.
        /// </summary>
        /// <param name="line">The BASIC line, without RETURN, at most 39 characters.</param>
        /// <param name="timeoutSeconds">Emulated seconds to wait for READY.</param>
        /// <returns>The screen text after the command, in upper case.</returns>
        public string Command(string line, int timeoutSeconds)
        {
            Type("SCNCLR\r");
            RunSeconds(1);
            Type(line + "\r");
            Step(line, "READY.", timeoutSeconds, afterText: line);
            return ScreenText();
        }

        /// <summary>True when a line of the serial bus log holds a text.</summary>
        /// <param name="text">The text, as the log writes it (bytes as two hex digits).</param>
        /// <returns>True when found.</returns>
        public bool BusLogHas(string text)
        {
            FlushMessage();
            for (int i = 0; i < _busLog.Count; i++)
            {
                if (_busLog[i].Contains(text, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        // LLFORMAT, then CREATE SYS, which goes on into REWRITE DOS. The drive must be in
        // install mode. Ends at "PRESS RESET ON HD TO REBOOT DOS".
        public void InstallSystem()
        {

            Step("power on, 40 columns", "READY.", 20);

            // ── LLFORMAT ──
            Type("RUN\"LLFORMAT\"\r");
            Step("RUN\"LLFORMAT\"", "TO CONTINUE", 120);
            Type("\r");
            Step("RETURN at the install mode text", "PRESS RETURN TO CONTINUE", 120);
            Type("\r");
            Step("RETURN to take the drive shown (device 0, unit 0)", "CONTINUE (Y/N)", 60);
            // LLFORMAT asks these two with INPUT (the screen shows "? " and waits for RETURN).
            Type("Y\r");
            Step("Y, RETURN", "ARE YOU SURE (Y/N)", 30);
            Type("Y\r");
            Step("Y, RETURN: format", "FORMAT COMPLETE", 600);
            Step("verify", "READY.", 1800, afterText: "FORMAT COMPLETE");

            // ── CREATE SYS, which goes on into REWRITE DOS ──
            Type("RUN\"CREATE SYS\"\r");
            Step("RUN\"CREATE SYS\"", "TO CREATE THE NEW SYSTEM", 120);
            Type("\r");
            Step("RETURN", "RETURN TO ACCEPT", 120);
            Type("\r");
            Step("RETURN: system starts at the block shown", "CLEAR AREA BELOW SYSTEM?", 60);
            Type("N");
            Step("N", "CREATING DEVICE TABLE", 60);
            Step("device table, partition table, then REWRITE DOS", "WRITING SYSTEM HEADER", 600);
            Step("REWRITE DOS writes the system", "PRESS RESET ON HD TO REBOOT DOS", 1800);
        }

        public void RunSeconds(int seconds)
        {
            RunTicks(seconds * TicksPerSecond);
        }

        // One step of the run: waits until the screen shows a text, writes the step with a
        // picture into the report, and fails with the full state when the text does not come.
        public void Step(string sent, string expectedText, int timeoutSeconds, string? afterText = null)
        {
            long deadline = Ticks + (timeoutSeconds * TicksPerSecond);
            bool seen = ScreenHas(expectedText, afterText);
            long nextProgress = Ticks + (ProgressSeconds * TicksPerSecond);
            while (!seen && Ticks < deadline)
            {
                RunTicks(10 * FrameTicks);
                seen = ScreenHas(expectedText, afterText);
                if (Ticks >= nextProgress)
                {
                    nextProgress = Ticks + (ProgressSeconds * TicksPerSecond);
                    WriteProgress(sent, expectedText);
                }
            }

            // A little more time so the picture shows the whole screen the program drew.
            RunTicks(25 * FrameTicks);
            string screen = ScreenText();
            OsTestReport? report = OsTestReport.Current;
            string? picture = report?.SaveScreen(((IGraphicsMachine)_machine).Display, sent);
            report?.Step(sent, seen ? "screen shows \"" + expectedText + "\"" : "NO \"" + expectedText + "\" after " + timeoutSeconds.ToString(CultureInfo.InvariantCulture) + " s", picture);
            report?.ScreenText("after: " + sent, screen);

            if (!seen)
            {
                Assert.Fail("Stopped at the step \"" + sent + "\": the screen did not show \"" + expectedText + "\" within "
                    + timeoutSeconds.ToString(CultureInfo.InvariantCulture) + " emulated seconds.\n" + Where() + "\nScreen:\n" + screen);
            }
        }

        public void Type(string text)
        {
            IInputMachine input = _machine;
            for (int i = 0; i < text.Length; i++)
            {
                bool shift;
                HostKey key = KeyFor(text[i], out shift);
                if (shift)
                {
                    input.KeyDown(HostKey.LeftShift);
                    RunTicks(FrameTicks);
                }
                input.KeyDown(key);
                RunTicks(3 * FrameTicks);
                input.KeyUp(key);
                if (shift)
                {
                    input.KeyUp(HostKey.LeftShift);
                }
                RunTicks(3 * FrameTicks);
            }
        }

        public bool ScreenHas(string text, string? afterText)
        {
            string screen = ScreenText();
            int from = 0;
            if (afterText != null)
            {
                from = screen.IndexOf(afterText, StringComparison.Ordinal);
                if (from < 0)
                {
                    return false;
                }
                from += afterText.Length;
            }
            return screen.IndexOf(text, from, StringComparison.Ordinal) >= 0;
        }

        public string ScreenText()
        {
            string[] lines = _machine.ReadScreenText();
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < lines.Length; i++)
            {
                text.Append(lines[i].TrimEnd());
                text.Append('\n');
            }
            return text.ToString().ToUpperInvariant();
        }

        // Where everything is, for a failure text: both processors, the drive's lamps, the
        // last SCSI commands and the last traffic on the serial bus.
        public string Where()
        {
            StringBuilder text = new StringBuilder();
            text.Append("C128 CPU at $").Append(_machine.ProgramCounter.ToString("X4", CultureInfo.InvariantCulture));
            text.Append("; CMD HD CPU at $").Append(Hd.ProgramCounter.ToString("X4", CultureInfo.InvariantCulture));
            text.Append(Hd.RomSwitchedIn ? " (boot ROM switched in)" : " (ROM switched out, RAM at $C000)");
            text.Append("; lamp latch $").Append(Hd.LampLatch.ToString("X2", CultureInfo.InvariantCulture));
            text.Append("; serial bus lines pulled: ").Append(_machine.IecBus.BusState.ToString());
            text.Append(" (by the CMD HD: ").Append(Hd.OutputLines.ToString());
            Lle1571Drive? floppy = _machine.BurstLleDrive as Lle1571Drive;
            text.Append(", by the 1571: ").Append(floppy != null ? floppy.OutputLines.ToString() : "no 1571");
            text.Append("; what is left is pulled by the C128)");
            text.Append("\nLast SCSI commands to the disk (").Append(_scsiLog.Count.ToString(CultureInfo.InvariantCulture)).Append(" in all):\n");
            AppendTail(text, _scsiLog);
            text.Append("Last on the serial bus (").Append(_busLog.Count.ToString(CultureInfo.InvariantCulture)).Append(" lines in all):\n");
            AppendTail(text, _busLog);
            return text.ToString();
        }

        // The first line with text after the line that holds a given text.
        public static string LineAfter(string screen, string text)
        {
            int at = screen.LastIndexOf(text, StringComparison.Ordinal);
            if (at < 0)
            {
                return string.Empty;
            }
            string[] lines = screen.Substring(at).Split('\n');
            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].Trim().Length > 0)
                {
                    return lines[i].Trim();
                }
            }
            return string.Empty;
        }

        // A drive status starts with two digits and a comma ("00, OK,00,00").
        public static bool StatusLooksRight(string status)
        {
            return status.Length > 3 && char.IsDigit(status[0]) && char.IsDigit(status[1]) && status[2] == ',';
        }

        /// <summary>Closes the hard disk file and removes the temporary folder.</summary>
        public void Dispose()
        {
            PowerOff();
            if (_tempFolder.Length == 0)
            {
                return;
            }
            try
            {
                Directory.Delete(_tempFolder, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        /// <summary>
        /// Makes a blank hard disk usable: install mode with LLFORMAT and CREATE SYS, then
        /// power off and on into configuration mode, where HD-TOOLS makes the two partitions
        /// (<see cref="MakePartitions"/>; the 1581 one is the default). About 15 minutes.
        /// </summary>
        /// <param name="bench">A new bench.</param>
        public static void InstallAndMakePartitions(C128CmdHdBench bench)
        {
            bench.PowerOn(DriveStart.Install);
            bench.InstallSystem();
            bench.PowerOn(DriveStart.Configuration);
            bench.MakePartitions();
        }

        /// <summary>
        /// Gives the bytes of the installed CMD HD boot ROM (<c>Drives/CMDHD/ROMs</c> under a
        /// data folder), or fails the test with the standard "ROM not installed" text.
        /// </summary>
        /// <returns>The ROM bytes.</returns>
        public static byte[] RequireHdRom()
        {
            return TestRoms.DriveRomBytes("CMD HD hard drive", "CMDHD", new[] { HdRomFile }, HdRomFileSize);
        }

        // ── Private methods ──

        // Finds the ROMs and the utilities disk, and makes the temporary folder with a copy of
        // the disk and a blank hard disk file. Done once in a test.
        private void PrepareFiles()
        {
            _tempFolder = Path.Combine(Path.GetTempPath(), "rc-cmdhd-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempFolder);

            // The original utilities disk is never mounted: a copy in the temporary folder is.
            string diskFolder = TestRoms.InstalledFolder(
                "Commodore 128, CMD utilities disk",
                Path.Combine(RetroCorePaths.MachinesSubfolder, RetroCorePaths.GetMachineFolderName(typeof(C128Machine)), "Disks", ToolsDiskFolder),
                ToolsDiskFile);
            _toolsDiskSource = Path.Combine(diskFolder, ToolsDiskFile);
            _toolsDisk = Path.Combine(_tempFolder, ToolsDiskFile);
            File.Copy(_toolsDiskSource, _toolsDisk, overwrite: true);

            _hdRom = RequireHdRom();

            _floppyRom = TestRoms.DriveRomBytes(Lle1571Drive.DriveDisplayName, Lle1571Drive.DriveFolderName,
                Lle1571Drive.RomFileNames, Lle1571Drive.RomImageSize);

            // The CMD HD disk: the smallest model, to keep the format and its check short.
            _hdFile = Path.Combine(_tempFolder, "hd20" + CmdHdDiskImage.FileExtension);
            CmdHdDiskImage.CreateBlank(_hdFile, CmdHdModel.Hd20);

            OsTestReport? report = OsTestReport.Current;
            if (report != null)
            {
                report.Option("Device 8", "real-ROM 1571, burst lines wired, a copy of " + ToolsDiskFile);
                report.Option("CMD HD", "boot ROM V2.80, HD-20 disk file (" + CmdHdDiskImage.SectorsOf(CmdHdModel.Hd20).ToString(CultureInfo.InvariantCulture) + " sectors of 512 bytes)");
                report.Option("Start", "8502 first, KERNAL trap off, 40 columns");
                report.Media("utilities disk (a copy is mounted)", _toolsDiskSource);
            }
        }

        private void RunTicks(long ticks)
        {
            long target = Ticks + ticks;
            while (Ticks < target)
            {
                _machine.Run(InstructionsPerSlice);
            }
        }

        // A long step is not silent: now and then the screen and the state are written to
        // progress.txt beside the pictures, so a run that takes an hour can be watched.
        private void WriteProgress(string sent, string waitingFor)
        {
            OsTestReport? report = OsTestReport.Current;
            if (report == null)
            {
                return;
            }
            string text = "Step \"" + sent + "\", waiting for \"" + waitingFor + "\", emulated second "
                + (Ticks / TicksPerSecond).ToString(CultureInfo.InvariantCulture) + "\n" + Where() + "\nScreen:\n" + ScreenText();
            File.WriteAllText(Path.Combine(report.EnsureScreenshotFolder(), "progress.txt"), text);
        }

        private static void AppendTail(StringBuilder text, List<string> log)
        {
            int first = log.Count > LogTail ? log.Count - LogTail : 0;
            for (int i = first; i < log.Count; i++)
            {
                text.Append("  ").Append(log[i]).Append('\n');
            }
        }

        private void OnScsiCommand(byte[] cdb, int size)
        {
            StringBuilder line = new StringBuilder();
            for (int i = 0; i < size; i++)
            {
                if (i > 0)
                {
                    line.Append(' ');
                }
                line.Append(cdb[i].ToString("X2", CultureInfo.InvariantCulture));
            }
            _scsiLog.Add(line.ToString());
        }

        private void OnBusCommand(IECCommandInfo command, byte rawByte)
        {
            FlushMessage();
            _busLog.Add(command.Command.ToString() + " " + command.Address.ToString(CultureInfo.InvariantCulture)
                + " ($" + rawByte.ToString("X2", CultureInfo.InvariantCulture) + ")");
        }

        private void OnBusData(byte data, IecByteDirection direction, bool eoi)
        {
            string head = direction == IecByteDirection.DeviceToController ? "from device:" : "to device:";
            if (head != _messageHead)
            {
                FlushMessage();
                _messageHead = head;
            }
            if (_messageLength < _message.Length)
            {
                _message[_messageLength++] = data;
            }
            _messageTotal++;
        }

        // Writes the data bytes gathered since the last bus command as one log line.
        private void FlushMessage()
        {
            if (_messageTotal == 0)
            {
                return;
            }
            StringBuilder line = new StringBuilder();
            line.Append("  ").Append(_messageHead).Append(' ').Append(_messageTotal.ToString(CultureInfo.InvariantCulture)).Append(" bytes:");
            for (int i = 0; i < _messageLength; i++)
            {
                line.Append(' ').Append(_message[i].ToString("X2", CultureInfo.InvariantCulture));
            }
            if (_messageTotal > _messageLength)
            {
                line.Append(" ...");
            }
            _busLog.Add(line.ToString());
            _messageLength = 0;
            _messageTotal = 0;
            _messageHead = string.Empty;
        }

        private static HostKey KeyFor(char c, out bool shift)
        {
            shift = false;
            if (c >= 'A' && c <= 'Z')
            {
                return (HostKey)((int)HostKey.A + (c - 'A'));
            }
            if (c >= '0' && c <= '9')
            {
                return (HostKey)((int)HostKey.D0 + (c - '0'));
            }
            switch (c)
            {
                case ' ': return HostKey.Space;
                case ',': return HostKey.OemComma;
                case '\r': return HostKey.Return;
                case '"':
                    // Shift + 2 on the C128 keyboard (C128KeyboardMatrix: the 2 key carries '"').
                    shift = true;
                    return HostKey.D2;
                case ':': return HostKey.Oem8;
                case ';': return HostKey.Oem1;
                case '=': return HostKey.OemPlus;
                case '@': return HostKey.Oem3;
                case '*': return HostKey.Multiply;
                case '/': return HostKey.Oem2;
                case '(':
                    shift = true;
                    return HostKey.D8;
                case ')':
                    shift = true;
                    return HostKey.D9;
                case '+': return HostKey.Add;
                case '-': return HostKey.OemMinus;
                case '.': return HostKey.OemPeriod;
                case '$':
                    // Shift + 4 (C128KeyboardMatrix: the 4 key carries '$').
                    shift = true;
                    return HostKey.D4;
                default:
                    throw new ArgumentException("This test cannot type the character '" + c + "'.");
            }
        }

        // ── Nested types ──

        // How the drive is started (which buttons are held at its reset).
        internal enum DriveStart
        {
            // No button: the boot ROM looks for the DOS on the disk and starts it.
            Normal,

            // SWAP 8 and SWAP 9 held: install mode, for LLFORMAT and CREATE SYS (manual page 3-6).
            Install,

            // WRITE PROTECT held: configuration mode, for HD-TOOLS (manual page A-2).
            Configuration,
        }
    }
}
