//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The Sun-4c auxiliary I/O register, one test per line of the SPARCstation-1
    /// Programmer's Model 4.2.1.10 (S4 Chip Set 960-1043-03, PDF p22-23).
    /// </summary>
    [TestFixture]
    public class Sun4cAuxIOTests
    {
        [Test]
        public void Reset_SetsAllBitsToOne()
        {
            // "All bits are set to one on reset."
            Sun4cAuxIO aux = new Sun4cAuxIO();
            Assert.That(aux.Register, Is.EqualTo((byte)0xFF));
            Assert.That(aux.Led, Is.True);
            Assert.That(aux.FloppyDriveSelect, Is.True);
            Assert.That(aux.FloppyTerminalCount, Is.True);
            Assert.That(aux.FloppyEject, Is.True);
        }

        [Test]
        public void DefaultBase_Is0xF7400003()
        {
            IMemoryDevice aux = new Sun4cAuxIO();
            Assert.That(aux.StartAddress, Is.EqualTo(0xF740_0003u));
            Assert.That(aux.Size, Is.EqualTo(1u));
        }

        [Test]
        public void BitLayout_MatchesTheProgrammersModel()
        {
            // 7 6 5 4 3 2 1 0 = 1 1 D C S T E L.
            Assert.That(Sun4cAuxIO.AUX_LED, Is.EqualTo((byte)0x01));
            Assert.That(Sun4cAuxIO.AUX_EJECT, Is.EqualTo((byte)0x02));
            Assert.That(Sun4cAuxIO.AUX_FLOPPY_TC, Is.EqualTo((byte)0x04));
            Assert.That(Sun4cAuxIO.AUX_DRIVE_SELECT, Is.EqualTo((byte)0x08));
            Assert.That(Sun4cAuxIO.AUX_DISK_CHANGE, Is.EqualTo((byte)0x10));
            Assert.That(Sun4cAuxIO.AUX_DENSITY, Is.EqualTo((byte)0x20));
        }

        [Test]
        public void Read_UnusedBitsReadOne_InputsComeFromTheDrive()
        {
            Sun4cAuxIO aux = new Sun4cAuxIO();
            aux.Write(0x00);
            Assert.That(aux.Read(), Is.EqualTo((byte)0xC0), "bits 7-6 read 1; no drive input set");

            aux.DensityInput = true;
            Assert.That(aux.Read() & Sun4cAuxIO.AUX_DENSITY, Is.EqualTo(Sun4cAuxIO.AUX_DENSITY), "D is an input");
        }

        [Test]
        public void DiskChange_ReadsOnlyWhenWrittenAsOne()
        {
            // "This bit must always be written as one in order for it to work."
            Sun4cAuxIO aux = new Sun4cAuxIO();
            aux.DiskChangeInput = true;

            aux.Write(0x00);
            Assert.That(aux.Read() & Sun4cAuxIO.AUX_DISK_CHANGE, Is.EqualTo(0), "written 0: reads 0");

            aux.Write(Sun4cAuxIO.AUX_DISK_CHANGE);
            Assert.That(aux.Read() & Sun4cAuxIO.AUX_DISK_CHANGE, Is.EqualTo(Sun4cAuxIO.AUX_DISK_CHANGE), "written 1: the drive's line");
        }

        [Test]
        public void Write_OutputBitsReadBack()
        {
            Sun4cAuxIO aux = new Sun4cAuxIO();
            aux.Write((byte)(Sun4cAuxIO.AUX_DRIVE_SELECT | Sun4cAuxIO.AUX_LED));
            Assert.That(aux.Read(), Is.EqualTo((byte)(0xC0 | Sun4cAuxIO.AUX_DRIVE_SELECT | Sun4cAuxIO.AUX_LED)));
            Assert.That(aux.FloppyDriveSelect, Is.True);
            Assert.That(aux.FloppyEject, Is.False);
            Assert.That(aux.FloppyTerminalCount, Is.False);
        }

        [Test]
        public void OnLedChanged_FiresOnTransitionOnly()
        {
            Sun4cAuxIO aux = new Sun4cAuxIO();
            List<bool> seen = new List<bool>();
            aux.OnLedChanged += b => seen.Add(b);

            aux.Write(Sun4cAuxIO.AUX_LED);          // on after reset already, no fire
            aux.Write(0);                          // off, fire(false)
            aux.Write(0);                          // no change
            aux.Write(Sun4cAuxIO.AUX_LED);          // on, fire(true)

            Assert.That(seen, Is.EqualTo(new[] { false, true }));
        }

        [Test]
        public void OutputLineEvents_FireForSelectTcAndEject()
        {
            Sun4cAuxIO aux = new Sun4cAuxIO();
            aux.Write(0);
            List<string> seen = new List<string>();
            aux.OnDriveSelectChanged += b => seen.Add($"S{b}");
            aux.OnTerminalCountChanged += b => seen.Add($"T{b}");
            aux.OnEjectChanged += b => seen.Add($"E{b}");

            aux.Write(Sun4cAuxIO.AUX_DRIVE_SELECT);
            aux.Write((byte)(Sun4cAuxIO.AUX_DRIVE_SELECT | Sun4cAuxIO.AUX_FLOPPY_TC));
            aux.Write(Sun4cAuxIO.AUX_EJECT);

            Assert.That(seen, Is.EqualTo(new[] { "STrue", "TTrue", "SFalse", "TFalse", "ETrue" }));
        }

        [Test]
        public void IMemoryDevice_ReadByte_WriteByte_HitTheChip()
        {
            Sun4cAuxIO aux = new Sun4cAuxIO();
            IMemoryDevice mem = aux;

            mem.WriteByte(0xF740_0003, Sun4cAuxIO.AUX_LED);
            Assert.That(mem.ReadByte(0xF740_0003), Is.EqualTo((byte)(0xC0 | Sun4cAuxIO.AUX_LED)));
            Assert.That(aux.Led, Is.True);
        }
    }
}
