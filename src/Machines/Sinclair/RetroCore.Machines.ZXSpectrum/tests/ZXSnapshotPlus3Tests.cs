//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Machines.Base;
using RetroCore.Machines.ZXSpectrum.Snapshot;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// Saved games of the ZX Spectrum +2A and +3: the machine numbers and the place of port <c>$1FFD</c> in the
    /// <c>.z80</c> and <c>.szx</c> files, and what loads into which machine.
    /// </summary>
    /// <remarks>
    /// Layouts: comp.sys.sinclair FAQ, "Z80 File Format" (hardware 7 "Spectrum +3", 13 "Spectrum +2A", byte 86 "Last
    /// OUT to port 0x1ffd", "any +3 machine becomes a +2A" with bit 7 of byte 37); "The zx-state File Format" 1.5
    /// (ZXSTMID_PLUS2A 4, ZXSTMID_PLUS3 5, ch1ffd in ZXSTSPECREGS, block ZXSTPLUS3).
    /// </remarks>
    [TestFixture]
    public sealed class ZXSnapshotPlus3Tests
    {
        /// <summary>
        /// A +2A and a +3 saved as <c>.z80</c> and as <c>.szx</c> and loaded into a second machine of the same kind:
        /// the file names the model, and registers, all eight banks, both paging ports, the border and the sound chip
        /// are the same. Tried with the usual memory map, with a map of RAM only, and with the paging locked.
        /// </summary>
        /// <param name="model">
        /// The machine.
        /// </param>
        /// <param name="extension">
        /// The kind of file.
        /// </param>
        /// <param name="port7FFD">
        /// The value of port <c>$7FFD</c> of the saved state.
        /// </param>
        /// <param name="port1FFD">
        /// The value of port <c>$1FFD</c> of the saved state.
        /// </param>
        [Test]
        public void Machine_SaveThenLoad_GivesTheSameState(
            [Values("+2a", "+3")] string model,
            [Values(".z80", ".szx")] string extension,
            [Values(0x13, 0x3F)] int port7FFD,
            [Values(0x00, 0x04, 0x03, 0x07)] int port1FFD)
        {
            SpectrumSnapshotModel kind = model == "+3" ? SpectrumSnapshotModel.SpectrumPlus3 : SpectrumSnapshotModel.SpectrumPlus2A;
            SpectrumSnapshot sample = Sample(kind);
            sample.Port7FFD = (byte)port7FFD;
            sample.Port1FFD = (byte)port1FFD;

            ZXSpectrumMachine first = new ZXSpectrumMachine(model);
            first.RestoreState(sample);
            SpectrumSnapshot saved = first.CaptureState();
            Assert.That(saved.Model, Is.EqualTo(kind));
            AssertSameMemory(sample, saved);
            Assert.That(saved.Port7FFD, Is.EqualTo(port7FFD));
            Assert.That(saved.Port1FFD, Is.EqualTo(port1FFD));

            byte[] file = SnapshotFiles.Write("game" + extension, saved);
            Assert.That(SnapshotFiles.Read("game" + extension, file).Model, Is.EqualTo(kind));
            ZXSpectrumMachine second = new ZXSpectrumMachine(model);
            Assert.That(((IProgramLoadable)second).LoadProgram(file, autoRun: false), Is.True);
            SpectrumSnapshot loaded = second.CaptureState();

            Assert.That(loaded.Model, Is.EqualTo(kind));
            AssertSameMemory(saved, loaded);
            Assert.That(loaded.AF, Is.EqualTo(saved.AF));
            Assert.That(loaded.PC, Is.EqualTo(saved.PC));
            Assert.That(loaded.SP, Is.EqualTo(saved.SP));
            Assert.That(loaded.IX, Is.EqualTo(saved.IX));
            Assert.That(loaded.AltHL, Is.EqualTo(saved.AltHL));
            Assert.That(loaded.I, Is.EqualTo(saved.I));
            Assert.That(loaded.R, Is.EqualTo(saved.R));
            Assert.That(loaded.InterruptMode, Is.EqualTo(saved.InterruptMode));
            Assert.That(loaded.Port7FFD, Is.EqualTo(port7FFD));
            Assert.That(loaded.Port1FFD, Is.EqualTo(port1FFD));
            Assert.That(loaded.Border, Is.EqualTo(saved.Border));
            Assert.That(loaded.SoundRegisters, Is.EqualTo(saved.SoundRegisters));
            Assert.That(loaded.SoundRegisterSelected, Is.EqualTo(saved.SoundRegisterSelected));

            // The memory map is in force in the second machine: the processor sees what the state says it sees.
            for (int quarter = 0; quarter < 4; quarter++)
            {
                int bank = saved.BankAt(quarter * 0x4000);
                if (bank < 0) continue;   // a ROM
                Assert.That(second.Bus.ReadMemory((uint)(quarter * 0x4000) + 0x123), Is.EqualTo(saved.Bank(bank)[0x123]), "quarter " + quarter);
            }
        }

        /// <summary>
        /// The bytes of a <c>.z80</c> file of a +3 and of a +2A: a second header of 55 bytes, hardware 7, port
        /// <c>$7FFD</c> at 35, port <c>$1FFD</c> at 86, and bit 7 of byte 37 for the +2A.
        /// </summary>
        /// <param name="model">
        /// The model of the state.
        /// </param>
        /// <param name="options">
        /// Byte 37 expected: bits 0 and 1, and bit 7 for the +2A.
        /// </param>
        [TestCase(SpectrumSnapshotModel.SpectrumPlus3, 0x03)]
        [TestCase(SpectrumSnapshotModel.SpectrumPlus2A, 0x83)]
        public void Z80_OfAPlus3_HasTheLongHeaderWithPort1FFD(SpectrumSnapshotModel model, int options)
        {
            SpectrumSnapshot sample = Sample(model);
            sample.Port1FFD = 0x0D;

            byte[] file = Z80File.Write(sample);

            Assert.That(file[30] | (file[31] << 8), Is.EqualTo(55), "length of the second header");
            Assert.That(file[34], Is.EqualTo(7), "hardware: Spectrum +3");
            Assert.That(file[35], Is.EqualTo(sample.Port7FFD));
            Assert.That(file[37], Is.EqualTo(options));
            Assert.That(file[86], Is.EqualTo(0x0D), "last OUT to port $1FFD");
            SpectrumSnapshot back = Z80File.Read(file);
            Assert.That(back.Model, Is.EqualTo(model));
            Assert.That(back.Port1FFD, Is.EqualTo(0x0D));
        }

        /// <summary>
        /// The hardware numbers other programs write: 7 and 8 for the +3, 13 for the +2A, and 7 with bit 7 of byte 37
        /// for the +2A.
        /// </summary>
        /// <param name="hardware">
        /// Byte 34.
        /// </param>
        /// <param name="options">
        /// Byte 37.
        /// </param>
        /// <param name="model">
        /// The model expected.
        /// </param>
        [TestCase(7, 0x00, SpectrumSnapshotModel.SpectrumPlus3)]
        [TestCase(8, 0x00, SpectrumSnapshotModel.SpectrumPlus3)]
        [TestCase(7, 0x80, SpectrumSnapshotModel.SpectrumPlus2A)]
        [TestCase(13, 0x00, SpectrumSnapshotModel.SpectrumPlus2A)]
        public void Z80_HardwareNumbers_NameThePlus3AndThePlus2A(int hardware, int options, SpectrumSnapshotModel model)
        {
            byte[] file = Z80File.Write(Sample(SpectrumSnapshotModel.SpectrumPlus3));
            file[34] = (byte)hardware;
            file[37] = (byte)(0x03 | options);

            Assert.That(Z80File.Read(file).Model, Is.EqualTo(model));
        }

        /// <summary>
        /// A <c>.z80</c> file of a +3 with a second header of 54 bytes has no place for port <c>$1FFD</c>: it is
        /// refused, and the message says why.
        /// </summary>
        [Test]
        public void Z80_OfAPlus3_WithoutPort1FFD_IsRefused()
        {
            byte[] file = new byte[30 + 2 + 54 + 3 + 0x4000];
            file[30] = 54;
            file[34] = 7;
            int block = 30 + 2 + 54;
            file[block] = 0xFF; file[block + 1] = 0xFF; file[block + 2] = 8;

            NotSupportedException? ex = Assert.Throws<NotSupportedException>(() => Z80File.Read(file));
            Assert.That(ex!.Message, Does.Contain("+3").And.Contain("$1FFD"));
        }

        /// <summary>
        /// The bytes of a <c>.szx</c> file: machine 4 for the +2A and 5 for the +3, port <c>$1FFD</c> in the third
        /// byte of the block SPCR, and for the +3 the block "+3" with one drive and the motor bit.
        /// </summary>
        /// <param name="model">
        /// The model of the state.
        /// </param>
        /// <param name="machine">
        /// The machine number expected in the header.
        /// </param>
        /// <param name="hasDiskBlock">
        /// Whether the file must have the block "+3".
        /// </param>
        [TestCase(SpectrumSnapshotModel.SpectrumPlus2A, 4, false)]
        [TestCase(SpectrumSnapshotModel.SpectrumPlus3, 5, true)]
        public void Szx_OfAPlus3_HasMachineNumberPort1FFDAndTheDiskBlock(SpectrumSnapshotModel model, int machine, bool hasDiskBlock)
        {
            SpectrumSnapshot sample = Sample(model);
            sample.Port1FFD = 0x0C;   // ROM 2 or 3, motor on

            byte[] file = SzxFile.Write(sample);

            Assert.That(file[6], Is.EqualTo(machine));
            int spcr = Find(file, "SPCR");
            Assert.That(spcr, Is.GreaterThan(0));
            Assert.That(file[spcr + 8 + 1], Is.EqualTo(sample.Port7FFD), "ch7ffd");
            Assert.That(file[spcr + 8 + 2], Is.EqualTo(0x0C), "ch1ffd");
            int disk = Find(file, "+3\0\0");
            Assert.That(disk > 0, Is.EqualTo(hasDiskBlock), "block +3");
            if (hasDiskBlock)
            {
                Assert.That(BitConverter.ToUInt32(file, disk + 4), Is.EqualTo(2u), "size of the block");
                Assert.That(file[disk + 8], Is.EqualTo(1), "chNumDrives");
                Assert.That(file[disk + 9], Is.EqualTo(1), "fMotorOn");
            }

            SpectrumSnapshot back = SzxFile.Read(file);
            Assert.That(back.Model, Is.EqualTo(model));
            Assert.That(back.Port1FFD, Is.EqualTo(0x0C));
        }

        /// <summary>
        /// A <c>.sna</c> file has one byte for port <c>$7FFD</c> and none for <c>$1FFD</c>: a +2A or a +3 is not
        /// written as one, and the message says which kinds to use.
        /// </summary>
        /// <param name="model">
        /// The machine.
        /// </param>
        [TestCase("+2a")]
        [TestCase("+3")]
        public void Sna_OfAPlus3_IsNotWritten(string model)
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine(model);

            NotSupportedException? ex = Assert.Throws<NotSupportedException>(() => SnapshotFiles.Write("game.sna", m.CaptureState()));
            Assert.That(ex!.Message, Does.Contain("$1FFD").And.Contain(".z80 or .szx"));
        }

        /// <summary>
        /// The +2A and the +3 have the same memory, paging ports, sound chip and ROMs: a saved game of one loads into
        /// the other. A machine without port <c>$1FFD</c> refuses it with a message that names the machine to start.
        /// </summary>
        [Test]
        public void SavedGamesOfThePlus2AAndThePlus3_LoadIntoEachOther_AndNotIntoAMachineWithoutPort1FFD()
        {
            SpectrumSnapshot ofA = Sample(SpectrumSnapshotModel.SpectrumPlus2A);
            SpectrumSnapshot of3 = Sample(SpectrumSnapshotModel.SpectrumPlus3);
            ofA.Port1FFD = 0x05;
            of3.Port1FFD = 0x04;

            ZXSpectrumMachine three = new ZXSpectrumMachine("+3");
            Assert.That(((IProgramLoadable)three).LoadProgram(SzxFile.Write(ofA), autoRun: false), Is.True);
            AssertSameMemory(ofA, three.CaptureState());
            Assert.That(three.CaptureState().Port1FFD, Is.EqualTo(0x05));
            Assert.That(three.CaptureState().Model, Is.EqualTo(SpectrumSnapshotModel.SpectrumPlus3), "saved again, it is a game of the +3");

            ZXSpectrumMachine a = new ZXSpectrumMachine("+2a");
            Assert.That(((IProgramLoadable)a).LoadProgram(Z80File.Write(of3), autoRun: false), Is.True);
            AssertSameMemory(of3, a.CaptureState());
            Assert.That(a.CaptureState().Port1FFD, Is.EqualTo(0x04));

            string[] others = { "16k", "48k", "128k", "+2" };
            for (int i = 0; i < others.Length; i++)
            {
                ZXSpectrumMachine m = new ZXSpectrumMachine(others[i]);
                string? why = m.WhyNotRestorable(of3);
                Assert.That(why, Does.Contain("ZX Spectrum +3").And.Contain("Start the ZX Spectrum +3"), others[i]);
                Assert.That(((IProgramLoadable)m).LoadProgram(SzxFile.Write(of3), autoRun: false), Is.False, others[i]);
            }
        }

        /// <summary>
        /// A saved game of a 48K or of a 128 loads into a +3 with port <c>$1FFD</c> at 4, the value the +3 itself has
        /// there in 48 BASIC: bit 4 of <c>$7FFD</c> then picks between +3DOS and the 48 BASIC ROM. A 48K game also
        /// gets <c>$7FFD</c> at <c>$30</c>, locked.
        /// </summary>
        [Test]
        public void SavedGamesOfA48KAndOfA128_LoadIntoThePlus3_WithThe48BasicRom()
        {
            SpectrumSnapshot of48 = new SpectrumSnapshot(SpectrumSnapshotModel.Spectrum48K);
            Pattern(of48.Bank(5), 5);
            Pattern(of48.Bank(2), 2);
            Pattern(of48.Bank(0), 0);
            of48.SP = 0xFF40;
            of48.PC = 0x8765;

            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");
            Assert.That(((IProgramLoadable)m).LoadProgram(Z80File.Write(of48), autoRun: false), Is.True);
            SpectrumSnapshot loaded = m.CaptureState();
            Assert.That(loaded.Port7FFD, Is.EqualTo(0x30));
            Assert.That(loaded.Port1FFD, Is.EqualTo(0x04));
            Assert.That(((RetroCore.SystemBus.SystemBus)m.Bus).IsOverlayEnabled("ROM3"), Is.True, "48 BASIC is ROM 3");
            Assert.That(loaded.Bank(5), Is.EqualTo(of48.Bank(5)));
            Assert.That(loaded.Bank(2), Is.EqualTo(of48.Bank(2)));
            Assert.That(loaded.Bank(0), Is.EqualTo(of48.Bank(0)));

            SpectrumSnapshot of128 = Sample(SpectrumSnapshotModel.Spectrum128K);
            of128.Port7FFD = 0x13;   // ROM 1 of a 128, the 48 BASIC ROM
            ZXSpectrumMachine second = new ZXSpectrumMachine("+3");
            Assert.That(((IProgramLoadable)second).LoadProgram(SzxFile.Write(of128), autoRun: false), Is.True);
            AssertSameMemory(of128, second.CaptureState());
            Assert.That(second.CaptureState().Port1FFD, Is.EqualTo(0x04));
            Assert.That(((RetroCore.SystemBus.SystemBus)second.Bus).IsOverlayEnabled("ROM3"), Is.True, "48 BASIC is ROM 3");
        }

        // A state of a machine with eight banks, bank 3 at $C000, and the sound chip with a value in each register.
        private static SpectrumSnapshot Sample(SpectrumSnapshotModel model)
        {
            SpectrumSnapshot s = new SpectrumSnapshot(model);
            s.AF = 0x12D7;
            s.BC = 0x3456;
            s.DE = 0x789A;
            s.HL = 0x5678;
            s.AltAF = 0xBC41;
            s.AltBC = 0xDEF0;
            s.AltDE = 0x1357;
            s.AltHL = 0x2468;
            s.IX = 0xABCD;
            s.IY = 0x5C3A;
            s.SP = 0xFF40;
            s.PC = 0x8765;
            s.I = 0x3F;
            s.R = 0xA5;
            s.IFF1 = true;
            s.IFF2 = true;
            s.InterruptMode = 2;
            s.Border = 3;
            for (int bank = 0; bank < 8; bank++) Pattern(s.Bank(bank), bank);
            s.Port7FFD = 0x13;
            s.HasSoundRegisters = true;
            s.SoundRegisterSelected = 7;
            // Values that every register keeps: the chip has fewer than eight bits in some registers.
            byte[] values = { 0x12, 0x03, 0x45, 0x06, 0x78, 0x09, 0x1A, 0x38, 0x0B, 0x0C, 0x0D, 0xEE, 0xF0, 0x0A, 0x00, 0x00 };
            values.CopyTo(s.SoundRegisters, 0);
            return s;
        }

        private static void Pattern(byte[] bank, int number)
        {
            for (int i = 0; i < bank.Length; i++) bank[i] = (byte)((i * 7) + (i >> 8) + (number * 31));
            // Some long runs and ED bytes, so that the packing of the .z80 has work to do.
            for (int i = 0x1000; i < 0x1400; i++) bank[i] = (byte)number;
            bank[0x2000] = 0xED; bank[0x2001] = 0xED; bank[0x2002] = 0xED; bank[0x2004] = 0xED;
        }

        private static void AssertSameMemory(SpectrumSnapshot a, SpectrumSnapshot b)
        {
            for (int bank = 0; bank < SpectrumSnapshot.BankCount; bank++)
            {
                Assert.That(b.HasBank(bank), Is.EqualTo(a.HasBank(bank)), "bank " + bank + " is there");
                if (a.HasBank(bank)) Assert.That(b.Bank(bank), Is.EqualTo(a.Bank(bank)), "bank " + bank);
            }
        }

        // The offset of the first block of a .szx file with these four letters, or -1.
        private static int Find(byte[] file, string id)
        {
            int at = 8;
            while (at + 8 <= file.Length)
            {
                if (file[at] == id[0] && file[at + 1] == id[1] && file[at + 2] == id[2] && file[at + 3] == id[3]) return at;
                at += 8 + (int)BitConverter.ToUInt32(file, at + 4);
            }
            return -1;
        }
    }
}
