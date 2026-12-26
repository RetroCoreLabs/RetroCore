//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The PC/AT's CMOS survives the machine being switched off, the way the coin cell keeps it
    /// on a real board: what the guest writes (the BIOS setup) is saved to the machine's Nvram
    /// folder, one file per model, and a new machine starts from it. A saved CMOS then belongs
    /// to the BIOS setup: mounting a disk no longer writes a drive type into it.
    /// </summary>
    [TestFixture]
    public class PcAtCmosBatteryTests
    {
        private const ushort CmosIndex = 0x70;
        private const ushort CmosData = 0x71;

        private string _dir = "";

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "pcat-cmos-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void RemoveFolder()
        {
            try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        }

        [Test]
        public void WhatTheGuestWrites_IsInTheNextMachine()
        {
            PcAt486Cs4031Machine first = new PcAt486Cs4031Machine { NvramDirectoryOverride = _dir };
            WriteCmos(first, 0x12, 0xF0);   // drive C: type in 0x19
            WriteCmos(first, 0x19, 36);     // type 36, 1024/8/17, as set in the AMI setup
            WriteCmos(first, 0x40, 0xA5);   // a BIOS-private byte
            first.Stop();

            Assert.That(File.Exists(Path.Combine(_dir, "cmos-pcat486-cs4031.bin")), Is.True,
                "one file per model, named after the machine id");

            PcAt486Cs4031Machine second = new PcAt486Cs4031Machine { NvramDirectoryOverride = _dir };
            // Two files come back: the CMOS and, since 2026-11-16, the NE2000 station addresses
            // made once per machine (Ronny's decision; until then this was 1).
            Assert.That(second.LoadNonVolatileMemory(), Is.EqualTo(2));

            Assert.That(ReadCmos(second, 0x19), Is.EqualTo(36));
            Assert.That(ReadCmos(second, 0x40), Is.EqualTo(0xA5));
        }

        [Test]
        public void ASavedCmos_KeepsItsDriveType_WhenADiskIsMounted()
        {
            PcAt486Cs4031Machine first = new PcAt486Cs4031Machine { NvramDirectoryOverride = _dir };
            WriteCmos(first, 0x12, 0xF0);
            WriteCmos(first, 0x19, 36);
            first.Stop();

            PcAt486Cs4031Machine second = new PcAt486Cs4031Machine { NvramDirectoryOverride = _dir };
            second.LoadNonVolatileMemory();
            // A 10 MB disk is a much smaller drive type than 36; a board with no saved CMOS
            // would get that type written into its CMOS by the mount.
            Assert.That(second.MountHardDisk(0, new byte[10 * 1024 * 1024], "blank-10MB"), Is.True);

            Assert.That(ReadCmos(second, 0x12), Is.EqualTo(0xF0));
            Assert.That(ReadCmos(second, 0x19), Is.EqualTo(36), "the BIOS setup's drive type stays");
        }

        [Test]
        public void EachModel_KeepsItsOwnFile()
        {
            PcAt286Machine at = new PcAt286Machine { NvramDirectoryOverride = _dir };
            WriteCmos(at, 0x40, 0x11);
            at.Stop();

            PcAt486Cs4031Machine board = new PcAt486Cs4031Machine { NvramDirectoryOverride = _dir };
            Assert.That(board.LoadNonVolatileMemory(), Is.EqualTo(0), "the 286's CMOS is not the 486 board's");
            Assert.That(File.Exists(Path.Combine(_dir, "cmos-pcat286.bin")), Is.True);
        }

        private static void WriteCmos(PcAtMachineBase machine, byte index, byte value)
        {
            machine.Bus.WriteIO(CmosIndex, index);
            machine.Bus.WriteIO(CmosData, value);
        }

        private static byte ReadCmos(PcAtMachineBase machine, byte index)
        {
            machine.Bus.WriteIO(CmosIndex, index);
            return machine.Bus.ReadIO(CmosData);
        }
    }
}
