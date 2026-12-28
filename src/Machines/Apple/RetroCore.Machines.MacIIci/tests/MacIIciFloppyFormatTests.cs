//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Paths;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// The disk driver in the IIci's ROM formats a floppy on the emulated chip.
    /// </summary>
    [TestFixture]
    public class MacIIciFloppyFormatTests
    {
        // Plain RAM of a ROM that waits for a start-up disk.
        private const uint Program = 0x18000, ParameterBlock = 0x18100, ProgramEnd = Program + 0x10;

        // Parameter block (Inside Macintosh II-181).
        private const uint IoVRefNum = 22, IoRefNum = 24, CsCode = 26, CsParam = 28, ParameterBlockBytes = 0x80;

        /// <summary>
        /// The driver looks for sector 0 and the gap in front of it right after it wrote the last sector of
        /// a track, so the disk has to turn on from there; it gives up with an error if it does not.
        /// </summary>
        [Test]
        [Timeout(1_800_000)]
        public void FormatDisk_WritesEveryBlock()
        {
            const int DiskBytes = 800 * 1024, StartUp = 120_000_000, DiskSeen = 12_000_000, Longest = 700_000_000;
            string home = RetroCorePaths.GetMachineHome("Macintosh");
            MacIIciMachine machine = new MacIIciMachine();
            if (!machine.TryLoadRomFromDirectory(home)) Assert.Ignore("No Mac IIci ROM under " + home + ".");
            machine.Reset();
            for (int i = 0; i < StartUp; i++) machine.Run(1);

            // move #$2000,sr / lea ParameterBlock,a0 / _Control / nop / nop / bra.s *
            ushort[] program = { 0x46FC, 0x2000, 0x41F9, (ushort)(ParameterBlock >> 16), (ushort)(ParameterBlock & 0xFFFF), 0xA004, 0x4E71, 0x4E71, 0x60FE };
            for (int i = 0; i < program.Length; i++) WriteWord(machine, Program + (uint)i * 2, program[i]);
            machine.Cpu68030.State.PC = ProgramEnd;
            machine.Cpu68030.State.SupervisorFlag = 1;

            byte[] disk = new byte[DiskBytes];
            Array.Fill(disk, (byte)0x99);
            using MemoryStream image = new MemoryStream(disk);
            Assert.That(machine.Storage.Mount(MacIIciMachine.FloppySlotId, 0, image, "test.img", readOnly: false), Is.True);
            for (int i = 0; i < DiskSeen; i++) machine.Run(1);

            for (uint i = 0; i < ParameterBlockBytes; i += 2) WriteWord(machine, ParameterBlock + i, 0);
            WriteWord(machine, ParameterBlock + IoVRefNum, 1);
            WriteWord(machine, ParameterBlock + IoRefNum, 0xFFFB);
            WriteWord(machine, ParameterBlock + CsCode, 6);     // Format Disk (Technical Note #272)
            WriteWord(machine, ParameterBlock + CsParam, 2);    // two sides
            machine.Cpu68030.State.PC = Program;
            for (int i = 0; i < Longest && machine.Cpu68030.State.PC != ProgramEnd; i++) machine.Run(1);

            Assert.That(machine.Cpu68030.State.PC, Is.EqualTo(ProgramEnd), "the call came back");
            Assert.That((short)machine.Cpu68030.State.D0, Is.Zero, "its result");
            byte[] after = machine.StorageManager.ReadBlock(machine.Iwm.ControllerId, 0, 0, DiskBytes);
            for (int block = 0; block < DiskBytes / 512; block++)
            {
                Assert.That(after.AsSpan(block * 512, 512).IndexOf((byte)0x99), Is.EqualTo(-1), $"block {block} was written");
            }
        }

        private static void WriteWord(MacIIciMachine machine, uint address, uint value)
        {
            for (uint i = 0; i < 2; i++)
            {
                Assert.That(machine.Cpu68030.TryTranslateLogicalToPhysical(address + i, false, out uint physical), Is.True);
                machine.Bus.WriteMemory(physical, (byte)(value >> (i == 0 ? 8 : 0)));
            }
        }
    }
}
