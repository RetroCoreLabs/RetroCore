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
using RetroCore.Abstractions.Scheduling;
using RetroCore.CPU.MC68K;
using RetroCore.Machines.Amiga.Board;
using RetroCore.Machines.Amiga.Expansion;
using RetroCore.Machines.Base.Scheduler;
using RetroCore.Testing;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The Blizzard 1230 IV in the Amiga 1200: the 68030 with its own clock, the registers, and the way back to the 68EC020.
    /// </summary>
    [TestFixture]
    public class Amiga1200ProcessorCardTests
    {
        private const double BoardHz = AmigaMachineBase.PalClockHz * 2;
        private const uint CardMemory = 0x48000000;

        private const int NoOperation = 0x4E71;
        private const int BranchToItself = 0x60FE;

        // Gives the bus at once, except for the first request after Wait was set.
        private sealed class Board : IBusArbiter
        {
            public int Wait { get; set; }

            public int RequestBus(uint address, bool isWrite)
            {
                int wait = Wait;
                Wait = 0;
                return wait;
            }
        }

        [Test]
        public void TwoClocks_StayTogether_WithoutAccessesToTheBoard()
        {
            DeviceScheduler scheduler = new DeviceScheduler(BoardHz);
            Blizzard1230Clock clock = Clock(scheduler, new Board());
            long processor = 0;
            int waited = 0;
            for (int i = 0; processor < Blizzard1230Clock.ProcessorHz; i++)
            {
                int clocks = 1 + (i % 7);
                waited += clock.BeforeAccess(1, CardMemory, false);
                clock.AfterInstruction(clocks - 1);
                processor += clocks;
            }
            Assert.That(waited, Is.Zero);
            Assert.That(scheduler.CurrentTick, Is.EqualTo((long)(processor * BoardHz / Blizzard1230Clock.ProcessorHz)));
        }

        [Test]
        public void TwoClocks_StayTogether_WithWaitsForTheBoardAndForAnInterrupt()
        {
            DeviceScheduler scheduler = new DeviceScheduler(BoardHz);
            Board board = new Board();
            Blizzard1230Clock clock = Clock(scheduler, board);
            long processor = 0;
            for (int i = 0; i < 100_000; i++)
            {
                board.Wait = i % 9;
                processor += 2 + clock.BeforeAccess(2, 0xDFF000, true);
                clock.AfterInstruction(i % 5);
                processor += i % 5;
                if (i % 10 == 0) processor += clock.WhileWaiting(100);
            }
            double expected = processor * BoardHz / Blizzard1230Clock.ProcessorHz;
            Assert.That(scheduler.CurrentTick, Is.EqualTo(expected).Within(1));
        }

        [Test]
        public void AnAccessToTheBoard_TakesThreeOfItsClocks_FromTheNextOneOn()
        {
            DeviceScheduler scheduler = new DeviceScheduler(BoardHz);
            Blizzard1230Clock clock = Clock(scheduler, new Board());
            int waited = clock.BeforeAccess(2, 0xF80000, false);
            // Two clocks of 50 MHz are 40 ns, 0.57 of a board clock: the access starts at 1, has its data at 3, ends at 4.
            Assert.That(scheduler.CurrentTick, Is.EqualTo(3));
            clock.AfterInstruction(0);
            Assert.That(scheduler.CurrentTick, Is.EqualTo(4));
            Assert.That(2 + waited, Is.EqualTo((int)Math.Ceiling(4 * Blizzard1230Clock.ProcessorHz / BoardHz)));
        }

        /// <summary>
        /// The 68030 of the card uses the bus as the processor of the board does: the activity window sees each fetch,
        /// read and write, and data breakpoints stop in both forms, in the memory of the card and on a register of CIA-A.
        /// </summary>
        [Test]
        public void WithTheCard_TheActivityWindowAndDataBreakpoints_SeeEveryAccess()
        {
            Amiga1200Machine machine = WithCard(8, TestRom.With(BranchToItself));
            BusSeesEveryAccessCheck.Run(machine, machine.Processor, CardMemory + 0x1000, CardMemory + 0x1000);
            DataBreakpointFormsCheck.Run(machine, machine.Processor, AccessLoop.For68000(CardMemory + 0x4000, CardMemory + 0x5000, 0xBFE301));
        }

        [Test]
        public void WithTheCard_AProgramInItsMemoryRunsAt50Megahertz_AndTheChipsKeepTheirTime()
        {
            Amiga1200Machine machine = WithCard(8, TestRom.With(0x4EF9, 0x4800, 0x0000));   // JMP $48000000
            machine.Bus.WriteMemory16(CardMemory, NoOperation);
            machine.Bus.WriteMemory16(CardMemory + 2, 0x60FC);   // BRA back to the NOP
            Assert.That(machine.Processor.Level, Is.EqualTo(CpuLevel.M68030));
            Assert.That(machine.CpuClockHz, Is.EqualTo(50_000_000));
            machine.Run(10);
            long clocks = machine.Cpu.TotalCycles;
            long ticks = machine.DeviceScheduler!.CurrentTick;
            TestRom.RunClocks(machine, 5_000_000);
            Assert.That(machine.Processor.State.PC, Is.GreaterThanOrEqualTo(CardMemory));
            Assert.That(machine.DeviceScheduler.CurrentTick - ticks, Is.EqualTo((machine.Cpu.TotalCycles - clocks) * BoardHz / 50_000_000).Within(1));
        }

        // MOVEQ #6,D1 ; MOVEC D1,DFC ; MOVEQ #$42,D0 ; MOVES.B D0,$80FFFF00 ; BRA.S itself
        [TestCase(6, true)]
        [TestCase(5, false)]
        public void KickstartInMemory_NeedsTheFunctionCodeOfAProgram(int functionCode, bool expected)
        {
            Amiga1200Machine machine = WithCard(1, TestRom.With(
                0x7200 | functionCode, 0x4E7B, 0x1001, 0x7042, 0x0E39, 0x0800, 0x80FF, 0xFF00, BranchToItself));
            machine.Run(5);
            Assert.That(machine.Blizzard!.IsKickstartInMemory, Is.EqualTo(expected));
            machine.ColdReset();
            Assert.That(machine.Blizzard!.IsKickstartInMemory, Is.False, "power off");
        }

        [Test]
        public void SwitchedOffByItsRegister_The68EC020GoesOn_UntilThePowerIsOff()
        {
            Amiga1200Machine machine = SwitchedOff();
            Assert.That(machine.Processor.State.PC, Is.EqualTo(0xF80200u));
            Assert.That(machine.CpuClockHz, Is.EqualTo(BoardHz));
            Assert.That(machine.Expansion.IsMappedAddress(0xE80000), Is.False, "no card in the slot");
            long clocks = machine.Cpu.TotalCycles;
            long ticks = machine.DeviceScheduler!.CurrentTick;
            machine.Run(1000);
            Assert.That(machine.DeviceScheduler.CurrentTick - ticks, Is.EqualTo(machine.Cpu.TotalCycles - clocks));

            machine.Reset();
            Assert.That(machine.Blizzard, Is.Null, "an ordinary reset");
            Assert.That(machine.Processor.Level, Is.EqualTo(CpuLevel.M68020), "an ordinary reset");

            machine.ColdReset();
            Assert.That(machine.Processor.Level, Is.EqualTo(CpuLevel.M68030));
            Assert.That(machine.Blizzard, Is.Not.Null);
            Assert.That(machine.Expansion.IsMappedAddress(0xE80000), Is.True);
        }

        // phase5, "Blizzard 1230-IV Turbo Board User's Manual": Ctrl and both Amiga keys, for more than 10 seconds.
        [TestCase(9.5, false)]
        [TestCase(10.5, true)]
        public void TheThreeKeys_BringTheCardBack_WhenHeldForMoreThanTenSeconds(double seconds, bool isBack)
        {
            Amiga1200Machine machine = SwitchedOff();
            HoldTheThreeKeys(machine, seconds);
            Assert.That(machine.Processor.Level, Is.EqualTo(isBack ? CpuLevel.M68030 : CpuLevel.M68020));
            Assert.That(machine.Blizzard, isBack ? Is.Not.Null : Is.Null);
            Assert.That(machine.Processor.State.HaltedFlag, Is.Zero, "the machine goes again");
        }

        private static void HoldTheThreeKeys(Amiga1200Machine machine, double seconds)
        {
            RunSeconds(machine, 2);
            machine.PressKey(0x63);
            machine.PressKey(0x66);
            machine.PressKey(0x67);
            RunSeconds(machine, seconds);
            Assert.That(machine.Processor.State.HaltedFlag, Is.Not.Zero, "held in reset");
            machine.ReleaseKey(0x67);
            // The program in the ROM would switch the card off again, so the run ends when the 68030 is there.
            long end = machine.DeviceScheduler!.CurrentTick + (long)(0.2 * BoardHz);
            while (machine.DeviceScheduler.CurrentTick < end && machine.Processor.Level != CpuLevel.M68030) machine.Run(1);
        }

        private static void RunSeconds(Amiga1200Machine machine, double seconds)
        {
            long end = machine.DeviceScheduler!.CurrentTick + (long)(seconds * BoardHz);
            while (machine.DeviceScheduler.CurrentTick < end) machine.Run(100);
        }

        // What the card's program does for key 2: the two start addresses at 0, the ROM away from there, and $CAFE.
        private static Amiga1200Machine SwitchedOff()
        {
            Amiga1200Machine machine = WithCard(4, TestRom.With(
                0x13FC, 0x0003, 0x00BF, 0xE201,   // MOVE.B #3,$BFE201
                0x23FC, 0x0004, 0x0000, 0x0000, 0x0000,   // MOVE.L #$40000,$0
                0x23FC, 0x00F8, 0x0200, 0x0000, 0x0004,   // MOVE.L #$F80200,$4
                0x7206, 0x4E7B, 0x1001,   // MOVEQ #6,D1 ; MOVEC D1,DFC
                0x303C, 0xCAFE,   // MOVE.W #$CAFE,D0
                0x0E79, 0x0800, 0x80F0, 0x0000));   // MOVES.W D0,$80F00000
            machine.Run(7);
            Assert.That(machine.Processor.Level, Is.EqualTo(CpuLevel.M68020), "switched off");
            Assert.That(machine.Blizzard, Is.Null, "switched off");
            return machine;
        }

        [Test]
        public void TakenOutByTheOption_TheMachineIsAsBefore()
        {
            Amiga1200Machine machine = WithCard(128, TestRom.With(BranchToItself));
            machine.ConfigureFromArgs(new[] { "--cpucard=none", "--fastram=2048" });
            Assert.That(machine.Processor.Level, Is.EqualTo(CpuLevel.M68020));
            Assert.That(machine.CpuClockHz, Is.EqualTo(BoardHz));
            Assert.That(machine.Processor.AddressMask, Is.EqualTo(0x00FFFFFF));
            Assert.That(machine.Expansion.IsMappedAddress(0xE80000), Is.True, "the memory card");
        }

        [Test]
        public void The68882_SitsOnTheCard_AndLeavesWithIt()
        {
            Amiga1200Machine machine = WithCard(8, TestRom.With(Amiga4000BoardTests.s_sixThroughFloatingPoint));
            machine.Run(3);
            Assert.That(machine.Processor.State.D0, Is.Zero, "an empty socket");
            machine.ConfigureFromArgs(new[] { "--fpu=68882" });
            machine.Run(3);
            Assert.That(machine.Processor.State.D0, Is.EqualTo(6u));
            machine.ConfigureFromArgs(new[] { "--cpucard=none" });
            machine.Run(3);
            Assert.That(machine.Processor.State.D0, Is.Zero, "the card is out");
        }

        [TestCase("--fpu=68882")]
        [TestCase("--cpucard=blizzard1230-3")]
        [TestCase("--cpucard=on")]
        [TestCase("--cpucard=blizzard1230-8", "--fastram=1024")]
        public void Options_ThatCannotBe_AreRefused_AndNothingChanges(params string[] options)
        {
            Amiga1200Machine machine = new Amiga1200Machine(TestRom.With(BranchToItself));
            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(options));
            Assert.That(machine.Processor.Level, Is.EqualTo(CpuLevel.M68020));
        }

        [Test]
        public void WithoutItsRom_TheCardIsRefused_AndTheMessageNamesTheFile()
        {
            Amiga1200Machine machine = new Amiga1200Machine(TestRom.With(BranchToItself));
            string home = NewHome();
            using RetroCorePaths.FoldersScope scope = RetroCorePaths.UseFoldersUntilDisposed(home, home);
            Assert.That(() => machine.ConfigureFromArgs(new[] { "--cpucard=blizzard1230-8" }),
                Throws.ArgumentException.With.Message.Contains("blizzard-1230-iv.rom"));
            Assert.That(machine.Processor.Level, Is.EqualTo(CpuLevel.M68020));
        }

        /// <summary>
        /// An Amiga 1200 with the card, and with a card ROM that does nothing.
        /// </summary>
        private static Amiga1200Machine WithCard(int megabytes, byte[] kickstart) => WithCard(megabytes, kickstart, new byte[Blizzard1230Card.RomFileBytes]);

        /// <summary>
        /// An Amiga 1200 with the card, whose ROM is put in a folder of the test's own.
        /// </summary>
        internal static Amiga1200Machine WithCard(int megabytes, byte[] kickstart, byte[] cardRom)
        {
            string home = NewHome();
            try
            {
                using RetroCorePaths.FoldersScope scope = RetroCorePaths.UseFoldersUntilDisposed(home, home);
                string roms = RetroCorePaths.GetMachineRomsRoot(typeof(Amiga1200Machine));
                Directory.CreateDirectory(roms);
                File.WriteAllBytes(Path.Combine(roms, "blizzard-1230-iv.rom"), cardRom);
                Amiga1200Machine machine = new Amiga1200Machine(kickstart);
                machine.ConfigureFromArgs(new[] { "--cpucard=blizzard1230-" + megabytes });
                return machine;
            }
            finally
            {
                if (Directory.Exists(home)) Directory.Delete(home, recursive: true);
            }
        }

        private static string NewHome() => Path.Combine(Path.GetTempPath(), "RetroCoreAmigaTests", Guid.NewGuid().ToString("N"));

        private static Blizzard1230Clock Clock(DeviceScheduler scheduler, IBusArbiter arbiter)
        {
            AmigaBoard board = new AmigaBoard(AmigaModel.A1200);
            return new Blizzard1230Clock(scheduler, arbiter, new Blizzard1230Card(board.Bus, board.Rom, new byte[Blizzard1230Card.RomFileBytes], 1));
        }
    }
}
