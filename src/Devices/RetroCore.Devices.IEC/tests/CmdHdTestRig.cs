//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Devices.IEC.Lle;
using RetroCore.Devices.SCSI;
using RetroCore.Testing;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// What every CMD HD test needs: the boot ROM from the data folder (the test fails when it
    /// is not there), a drive with a blank disk kept in memory, and a list of the SCSI
    /// commands the ROM sent.
    /// </summary>
    internal sealed class CmdHdTestRig
    {
        // ── Fields ──

        private readonly List<byte[]> _commands = new List<byte[]>();

        // ── Constants ──

        /// <summary>
        /// A small disk for tests: 1024 sectors (512 KB). The boot ROM looks for the system
        /// area every 128 sectors until the disk refuses the read (ROM $D164), so a small
        /// disk keeps that search short.
        /// </summary>
        public const long SmallDiskSectors = 1024;

        /// <summary>First address of the boot ROM's main loop (ROM $CECF).</summary>
        public const ushort MainLoopStart = 0xCECF;

        /// <summary>Last address of the instructions of the main loop itself (ROM $CEED).</summary>
        public const ushort MainLoopEnd = 0xCEED;

        // The drive's folder under Drives, its ROM file and the file's size (the 16 KB ROM twice).
        private const string RomFolderName = "CMDHD";

        private const int RomFileSize = 0x8000;

        private static readonly string[] s_romFileNames = { "cmd_hd_bootrom_v280.bin" };

        // ── Constructors ──

        public CmdHdTestRig(long sectors)
        {
            // The disk model lives in the SCSI device package; the drive makes it through the
            // SCSI bus package's factory, which needs the model registered.
            SCSIConfigurableHDDRegistration.Register();
            Image = CmdHdDiskImage.InMemory(sectors);
            Drive = new CmdHdDrive(RequireRom(), Image);
            Drive.ScsiDisk.OnCommand += NoteCommand;
        }

        // ── Properties ──

        public CmdHdDrive Drive { get; }

        public CmdHdDiskImage Image { get; }

        /// <summary>The SCSI commands the disk got, in order, each as its own bytes.</summary>
        public IReadOnlyList<byte[]> Commands => _commands;

        // ── Public methods ──

        /// <summary>
        /// The boot ROM from the installed drive ROM folder, <c>Drives/CMDHD/ROMs</c> under a
        /// data folder (<see cref="TestRoms.InstalledFolder"/> lists the data folders tried).
        /// A test is never skipped for a missing ROM: it fails and says where the file goes.
        /// </summary>
        public static byte[] RequireRom()
        {
            return TestRoms.DriveRomBytes("CMD HD hard drive", RomFolderName, s_romFileNames, RomFileSize);
        }

        /// <summary>
        /// Runs the drive until its CPU is in the main loop of the boot ROM, or the cycle
        /// limit is reached.
        /// </summary>
        /// <returns>Drive cycles used, or -1 when the main loop was not reached.</returns>
        public long RunToMainLoop(long maxCycles)
        {
            long cycles = 0;
            while (cycles < maxCycles)
            {
                ushort pc = Drive.ProgramCounter;
                if (Drive.RomSwitchedIn && pc >= MainLoopStart && pc <= MainLoopEnd)
                {
                    return cycles;
                }
                if (Drive.IsHalted)
                {
                    return -1;
                }
                cycles += Drive.Step();
            }
            return -1;
        }

        /// <summary>Runs the drive for a number of drive cycles.</summary>
        public void RunCycles(long cycles)
        {
            long done = 0;
            while (done < cycles && !Drive.IsHalted)
            {
                done += Drive.Step();
            }
        }

        /// <summary>The commands as text, one a line, for a failure message or a report.</summary>
        public string CommandsAsText()
        {
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < _commands.Count; i++)
            {
                byte[] cdb = _commands[i];
                for (int b = 0; b < cdb.Length; b++)
                {
                    text.Append(cdb[b].ToString("X2"));
                    text.Append(b + 1 < cdb.Length ? " " : "\n");
                }
            }
            return text.ToString();
        }

        // ── Private methods ──

        private void NoteCommand(byte[] cdb, int size)
        {
            byte[] copy = new byte[size];
            System.Array.Copy(cdb, copy, size);
            _commands.Add(copy);
        }
    }
}
