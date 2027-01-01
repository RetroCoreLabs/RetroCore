//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Paths;
using RetroCore.CPU.MC68K;
using RetroCore.Machines.Amiga.Expansion;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The Blizzard 1230 III in the Amiga 1200, with and without a ROM file.
    /// </summary>
    [TestFixture]
    public class Blizzard1230Mk3CardTests
    {
        private const int BranchToItself = 0x60FE;
        private const uint Pattern = 0x5AA5A55A;

        [TestCase(4)]
        [TestCase(8)]
        [TestCase(16)]
        [TestCase(32)]
        public void Memory_LiesRoundItsMiddle_BelowOneGigabyte(int megabytes)
        {
            Amiga1200Machine machine = WithCard(megabytes, TestRom.With(BranchToItself), null);
            uint half = (uint)megabytes * 0x80000;
            uint first = Blizzard1230Mk3Card.Middle - half;
            uint last = Blizzard1230Mk3Card.Middle + half - 4;
            machine.Bus.WriteMemory32(first, Pattern);
            machine.Bus.WriteMemory32(last, ~Pattern);
            Assert.That(machine.Bus.ReadMemory32(first), Is.EqualTo(Pattern));
            Assert.That(machine.Bus.ReadMemory32(last), Is.EqualTo(~Pattern));
            Assert.That(last, Is.LessThan(0x40000000u));
            Assert.That(machine.Processor.Level, Is.EqualTo(CpuLevel.M68030));
            Assert.That(machine.CpuClockHz, Is.EqualTo(50_000_000));
        }

        [Test]
        public void KickstartInMemory_IsTheLast512KilobytesBelow1F000000()
        {
            Amiga1200Machine machine = WithCard(8, TestRom.With(BranchToItself), null);
            machine.Bus.WriteMemory32(0x1EFFFFFC, Pattern);
            Assert.That(machine.Bus.ReadMemory32(0xFFFFFC), Is.Not.EqualTo(Pattern), "the ROM, before");
            machine.Blizzard!.PutKickstartInMemory();
            Assert.That(machine.Bus.ReadMemory32(0xFFFFFC), Is.EqualTo(Pattern));
        }

        [Test]
        public void WithoutARom_TheCardShowsPhase5_AndAStartProgram()
        {
            Amiga1200Machine machine = WithCard(16, TestRom.With(BranchToItself), null);
            Blizzard1230Mk3Card card = (Blizzard1230Mk3Card)machine.Blizzard!;
            Assert.That(card.HasOwnRom, Is.False);
            byte[] shown = card.Identity;
            Assert.That(AutoconfigIdentity.TypeOf(shown), Is.EqualTo(0xD2), "Zorro II with a start program, 128 KB");
            Assert.That((byte)~(shown[0x10] | shown[0x12] >> 4) << 8 | (byte)~(shown[0x14] | shown[0x16] >> 4), Is.EqualTo(8512));
        }

        /// <summary>
        /// The start program, run as Kickstart runs it, puts Kickstart in the memory of the card, gives the rest
        /// out and tells that its copy may stay.
        /// </summary>
        [TestCase(4, 0x1DE00000u)]
        [TestCase(32, 0x1D000000u)]
        public void WithoutARom_TheStartProgramCopiesKickstart_AndGivesOutTheRest(int megabytes, uint first)
        {
            const uint Copy = 0x2000;
            const uint ExecBase = 0x1000;
            const uint AddMemList = ExecBase - 618;   // exec.library
            const uint Supervisor = ExecBase - 30;
            Amiga1200Machine machine = WithCard(megabytes, TestRom.With(
                0x13FC, 0x0003, 0x00BF, 0xE201,   // MOVE.B #3,$BFE201
                0x4239, 0x00BF, 0xE001,           // CLR.B $BFE001: RAM at address 0
                0x2E7C, 0x0000, 0x8000,           // MOVEA.L #$8000,A7
                0x247C, 0x0000, 0x2000,           // MOVEA.L #$2000,A2: the copy
                0x7203, 0x4E7B, 0x1001,           // MOVEQ #3,D1 ; MOVEC D1,DFC: must be the same afterwards
                0x7463,                           // MOVEQ #$63,D2: and this
                0x4EB9, 0x0000, 0x200E,           // JSR to the start program
                BranchToItself), null);
            machine.Run(7);
            for (uint i = 0; i < 0x7E; i++) machine.Bus.WriteMemory(Copy + i, machine.Blizzard!.ReadByte(0x80 + i));
            machine.Bus.WriteMemory32(4, ExecBase);
            machine.Bus.WriteMemory16(AddMemList, 0x4E75);
            // Makes the frame of an exception and jumps to the routine in A5, which ends with RTE.
            int[] supervisor = { 0x205F, 0x4267, 0x2F08, 0x40E7, 0x4ED5 };
            for (int i = 0; i < supervisor.Length; i++) machine.Bus.WriteMemory16(Supervisor + (uint)i * 2, (ushort)supervisor[i]);
            uint resetProgram = machine.Bus.ReadMemory32(0xF80004);
            for (int i = 0; machine.Processor.State.PC != AddMemList && i < 1_000_000; i++) machine.Run(1);
            CpuState at = machine.Processor.State;
            Assert.That(at.PC, Is.EqualTo(AddMemList));
            Assert.That(at.D0, Is.EqualTo(((uint)megabytes << 20) - 0x80000), "size");
            Assert.That(at.D1, Is.EqualTo(5u), "public and fast");
            Assert.That(at.D2, Is.EqualTo(10u), "priority");
            Assert.That(at.A0, Is.EqualTo(first));
            Assert.That(machine.Blizzard!.IsKickstartInMemory, Is.True);
            Assert.That(machine.Bus.ReadMemory32(0x1EF80004), Is.EqualTo(resetProgram), "the copy");
            Assert.That(machine.Bus.ReadMemory32(0xF80004), Is.EqualTo(resetProgram), "in the place of the ROM");
            Assert.That(machine.Bus.ReadMemory(at.A1), Is.EqualTo((byte)'B'), "its name");
            machine.Run(20);
            Assert.That(machine.Processor.State.D0, Is.EqualTo(1u), "keep the copy");
            Assert.That(machine.Processor.State.D2, Is.EqualTo(0x63u));
            Assert.That(machine.Processor.State.DFC, Is.EqualTo(3u));
            Assert.That(machine.Processor.State.SSP, Is.EqualTo(0x8000u));
        }

        [Test]
        public void WithARomFile_TheCardShowsThatRom()
        {
            byte[] rom = new byte[0x8000];
            rom[0] = 0xD0;
            rom[2] = 0x20;
            rom[0x7FFF] = 0x55;
            Amiga1200Machine machine = WithCard(8, TestRom.With(BranchToItself), rom);
            Assert.That(((Blizzard1230Mk3Card)machine.Blizzard!).HasOwnRom, Is.True);
            Assert.That(machine.Blizzard!.Identity[0], Is.EqualTo(0xD0));
            Assert.That(machine.Blizzard!.ReadByte(0x7FFF), Is.EqualTo(0x55));
            Assert.That(machine.Blizzard!.ReadByte(0x8000), Is.EqualTo(0xFF), "nothing after the ROM");
        }

        [Test]
        public void OneCardAfterTheOther_LeavesNoMemoryOfTheFirst()
        {
            Amiga1200Machine machine = WithCard(8, TestRom.With(BranchToItself), null);
            machine.Bus.WriteMemory32(Blizzard1230Mk3Card.Middle, Pattern);
            machine.ConfigureFromArgs(new[] { "--cpucard=none" });
            Assert.That(machine.Processor.Level, Is.EqualTo(CpuLevel.M68020));
            machine.ConfigureFromArgs(new[] { "--cpucard=blizzard1230iii-4" });
            Assert.That(machine.Bus.ReadMemory32(Blizzard1230Mk3Card.Middle), Is.Zero);
        }

        [TestCase("--cpucard=blizzard1230iii-2")]
        [TestCase("--cpucard=blizzard1230iii-64")]
        [TestCase("--cpucard=blizzard1230iii-8", "--fastram=1024")]
        public void Options_ThatCannotBe_AreRefused(params string[] options)
        {
            Amiga1200Machine machine = new Amiga1200Machine(TestRom.With(BranchToItself));
            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(options));
            Assert.That(machine.Processor.Level, Is.EqualTo(CpuLevel.M68020));
        }

        /// <summary>
        /// Kickstart takes the memory of the card into its list, with the program that stands in for the ROM.
        /// </summary>
        [TestCase("3.0", 4)]
        [TestCase("3.1", 32)]
        [Explicit("Starts a real Kickstart.")]
        public void Kickstart_FindsTheMemory(string kickstart, int megabytes)
        {
            Amiga1200Machine machine = WithCard(megabytes, Amiga500KickstartPictureTests.Kickstart(kickstart, typeof(Amiga1200Machine)), null);
            TestRom.RunClocks(machine, (long)machine.CpuClockHz * 10);
            Assert.That(KickstartMemory.FastBytes(machine, out uint lowest), Is.EqualTo(((uint)megabytes << 20) - 0x80000));
            Assert.That(machine.Blizzard!.IsKickstartInMemory, Is.True);
            Assert.That(lowest, Is.EqualTo(Blizzard1230Mk3Card.Middle - ((uint)megabytes << 19)));

            // Kickstart now starts from the copy.
            machine.Reset();
            TestRom.RunClocks(machine, (long)machine.CpuClockHz * 10);
            Assert.That(KickstartMemory.FastBytes(machine, out _), Is.EqualTo(((uint)megabytes << 20) - 0x80000), "after a reset");
            Assert.That(Amiga500KickstartPictureTests.CountDots(machine, 0xFFFF0000u), Is.GreaterThan(200), "the picture that asks for a disk");
        }

        // The ROM folder is the test's own, with this ROM in it or with none.
        private static Amiga1200Machine WithCard(int megabytes, byte[] kickstart, byte[]? cardRom)
        {
            string home = Path.Combine(Path.GetTempPath(), "RetroCoreAmigaTests", Guid.NewGuid().ToString("N"));
            try
            {
                using RetroCorePaths.FoldersScope scope = RetroCorePaths.UseFoldersUntilDisposed(home, home);
                string roms = RetroCorePaths.GetMachineRomsRoot(typeof(Amiga1200Machine));
                Directory.CreateDirectory(roms);
                if (cardRom != null) File.WriteAllBytes(Path.Combine(roms, "blizzard-1230-iii.rom"), cardRom);
                Amiga1200Machine machine = new Amiga1200Machine(kickstart);
                machine.ConfigureFromArgs(new[] { "--cpucard=blizzard1230iii-" + megabytes });
                return machine;
            }
            finally
            {
                if (Directory.Exists(home)) Directory.Delete(home, recursive: true);
            }
        }
    }
}
