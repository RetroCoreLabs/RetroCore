//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.CPU.MOS6502;
using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Buses.IEC;
using RetroCore.Devices.IEC.Lle;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// The parts every real-ROM drive shares (<see cref="LleDriveBoard"/>,
    /// <see cref="LleDriveRoms"/>), tested with a tiny made-up board whose CPU runs nothing: each
    /// "instruction" takes a fixed number of cycles and the test reads what the base class did.
    /// </summary>
    [TestFixture]
    public class LleDriveBoardTests
    {
        /// <summary>A device number outside the jumper range is pulled into it; the jumper value counts from the lowest.</summary>
        [TestCase(8, 8, 0)]
        [TestCase(9, 9, 1)]
        [TestCase(11, 11, 3)]
        [TestCase(4, 8, 0)]
        [TestCase(30, 11, 3)]
        public void DeviceNumber_IsPulledIntoTheJumperRange(int asked, int expectedNumber, int expectedJumpers)
        {
            FakeBoard board = new FakeBoard(asked, cyclesPerStep: 3);
            Assert.That(board.DeviceNumber, Is.EqualTo(expectedNumber));
            Assert.That(board.JumperValue, Is.EqualTo(expectedJumpers));
        }

        /// <summary>
        /// The cycle budget: with instructions of 3 cycles and one drive cycle per host tick (a bus no scheduler clocks counts as 1 MHz), 30
        /// host ticks run 10 instructions; with the multiplier at 2 they run 20.
        /// </summary>
        [Test]
        public void Tick_RunsOneDriveCyclePerHostCycle_TimesTheMultiplier()
        {
            FakeBoard board = new FakeBoard(8, cyclesPerStep: 3);
            Assert.That(board.NeedsClock, Is.True);
            for (int i = 0; i < 30; i++) board.Tick();
            Assert.That(board.Steps, Is.EqualTo(10), "30 host cycles / 3 cycles per instruction");

            board.ClockMultiplier = 2;
            for (int i = 0; i < 30; i++) board.Tick();
            Assert.That(board.Steps, Is.EqualTo(10 + 20), "at 2 drive cycles per host cycle");
        }

        /// <summary>A halted CPU runs nothing more, from the clock or from Run.</summary>
        [Test]
        public void HaltedBoard_RunsNoInstructions()
        {
            FakeBoard board = new FakeBoard(8, cyclesPerStep: 3);
            Assert.That(board.Run(5), Is.EqualTo(5));
            board.Halted = true;
            for (int i = 0; i < 30; i++) board.Tick();
            Assert.That(board.Run(5), Is.EqualTo(0));
            Assert.That(board.Steps, Is.EqualTo(5));
        }

        /// <summary>
        /// A CPU the debugger has paused runs nothing, and no call waits for it. Afterwards it does not catch up.
        /// </summary>
        [Test]
        public void ABoardTheDebuggerHasPaused_StandsStill()
        {
            FakeBoard board = new FakeBoard(8, cyclesPerStep: 3);
            Assert.That(board.Run(5), Is.EqualTo(5));
            board.Cpu.EnterStopMode(StopMode.PAUSED, "test");
            for (int i = 0; i < 30; i++) board.Tick();
            Assert.That(board.Run(5), Is.Zero);
            Assert.That(board.Steps, Is.EqualTo(5));

            board.Cpu.ClearStopMode();
            Assert.That(board.Run(1), Is.EqualTo(1));
            Assert.That(board.Steps, Is.EqualTo(6));
        }

        /// <summary>
        /// When the computer stops too, the clocks that still come are the end of its last instruction: the board runs
        /// them afterwards.
        /// </summary>
        [Test]
        public void ABoardHeldWithItsComputer_RunsTheEndOfTheInstructionAfterwards()
        {
            FakeBoard board = new FakeBoard(8, cyclesPerStep: 3) { IsComputerHeld = () => true };
            for (int i = 0; i < 3; i++) board.Tick();
            Assert.That(board.Steps, Is.EqualTo(1));
            board.Cpu.EnterStopMode(StopMode.PAUSED, "test");
            for (int i = 0; i < 6; i++) board.Tick();
            Assert.That(board.Steps, Is.EqualTo(1), "it stands");

            board.Cpu.ClearStopMode();
            for (int i = 0; i < 3; i++) board.Tick();
            Assert.That(board.Steps, Is.EqualTo(4), "12 clocks in all");
        }

        /// <summary>The shared interrupt line is low while any chip pulls it and lets go only when all have.</summary>
        [Test]
        public void IrqLine_IsWiredOrOfItsSources()
        {
            FakeBoard board = new FakeBoard(8, cyclesPerStep: 3);
            board.Irq(0, true);
            Assert.That(board.CpuIrq, Is.True);
            board.Irq(2, true);
            board.Irq(0, false);
            Assert.That(board.CpuIrq, Is.True, "source 2 still pulls the line");
            board.Irq(2, false);
            Assert.That(board.CpuIrq, Is.False, "all sources released");
        }

        /// <summary>The ATN-acknowledge gate pulls DATA exactly when ATN and ATNA disagree.</summary>
        [TestCase(false, false, false)]
        [TestCase(true, false, true)]
        [TestCase(true, true, false)]
        [TestCase(false, true, true)]
        public void AtnAckGate_PullsDataWhenAtnAndAtnaDisagree(bool atn, bool atna, bool expected)
        {
            Assert.That(FakeBoard.Gate(atn, atna), Is.EqualTo(expected));
        }

        /// <summary>ATN edge finder: true once per change of level.</summary>
        [Test]
        public void AtnChanged_IsTrueOncePerEdge()
        {
            FakeBoard board = new FakeBoard(8, cyclesPerStep: 3);
            Assert.That(board.Atn(false), Is.False, "starts released");
            Assert.That(board.Atn(true), Is.True);
            Assert.That(board.Atn(true), Is.False);
            Assert.That(board.Atn(false), Is.True);
        }

        /// <summary>
        /// On the bus: a change of any line reaches the board's pins once it is seated, and a bus
        /// RESET resets the board and is not handed on as a line change.
        /// </summary>
        [Test]
        public void BusSeat_HandsLineChangesOn_AndABusResetResetsTheBoard()
        {
            IECBus bus = new IECBus();
            FakeBoard board = new FakeBoard(9, cyclesPerStep: 3);
            IecController host = new IecController();
            bus.AddDevice(host);
            bus.AddDevice(board);

            int presentsBefore = board.Presents;
            host.SetAtn(true);
            Assert.That(board.Presents, Is.GreaterThan(presentsBefore), "an ATN change is presented to the board");

            int resetsBefore = board.Resets;
            presentsBefore = board.Presents;
            host.SetReset(true);
            Assert.That(board.Resets, Is.GreaterThan(resetsBefore), "bus RESET resets the board");
            Assert.That(board.Presents, Is.EqualTo(presentsBefore), "and is not presented as a line change");
        }

        /// <summary>
        /// ROM lookup: <c>&lt;root&gt;/Drives/&lt;model&gt;/ROMs</c>, first name that exists with the
        /// right size; a file of the wrong size is passed over. Uses a folder of its own under the
        /// test's temp folder, never the user's data folder.
        /// </summary>
        [Test]
        public void RomLookup_TakesTheFirstFileOfTheRightSize()
        {
            string root = Path.Combine(TestContext.CurrentContext.WorkDirectory, "lle-rom-lookup-" + Guid.NewGuid().ToString("N"));
            try
            {
                string folder = LleDriveRoms.RomFolder(root, "9999");
                Assert.That(folder, Is.EqualTo(Path.Combine(root, "Drives", "9999", "ROMs")));
                string[] names = { "first.bin", "second.bin" };
                Assert.That(LleDriveRoms.FindIn(folder, names, 16), Is.Null, "no folder, no ROM");

                Directory.CreateDirectory(folder);
                File.WriteAllBytes(Path.Combine(folder, "first.bin"), new byte[8]);      // wrong size
                byte[] good = new byte[16];
                good[0] = 0xA9;
                File.WriteAllBytes(Path.Combine(folder, "second.bin"), good);

                byte[]? found = LleDriveRoms.FindIn(folder, names, 16);
                Assert.That(found, Is.Not.Null);
                Assert.That(found![0], Is.EqualTo(0xA9), "the wrong-size first file was passed over");

                File.WriteAllBytes(Path.Combine(folder, "first.bin"), new byte[16]);
                found = LleDriveRoms.FindIn(folder, names, 16);
                Assert.That(found![0], Is.EqualTo(0x00), "now the first name fits and wins");
            }
            finally
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, recursive: true);
                }
            }
        }

        // A board with no CPU: every instruction takes a fixed number of cycles.
        private sealed class FakeBoard : LleDriveBoard
        {
            private readonly int _cyclesPerStep;

            public FakeBoard(int deviceNumber, int cyclesPerStep)
                : base(deviceNumber, 8, 11)
            {
                _cyclesPerStep = cyclesPerStep;
            }

            public int Steps { get; private set; }

            public int Presents { get; private set; }

            public int Resets { get; private set; }

            public bool Halted { get; set; }

            public bool CpuIrq { get; private set; }

            public int JumperValue => DeviceJumperValue;

            public override bool IsHalted => Halted;

            // Runs nothing: Step is the fake's own. The board asks it whether the debugger has paused it.
            public override CpuMOS6502 Cpu { get; } = new CpuMOS6502(new RetroCore.SystemBus.SystemBus());

            public static bool Gate(bool atn, bool atna) => AtnAckPullsData(atn, atna);

            public void Irq(int source, bool asserted) => SetIrqSource(source, asserted);

            public bool Atn(bool asserted) => AtnChanged(asserted);

            public override int Step()
            {
                Steps++;
                return _cyclesPerStep;
            }

            public override void Reset()
            {
                Resets++;
                ResetSharedState();
                ReleaseAllBusLines();
            }

            protected override void PresentBus()
            {
                Presents++;
            }

            protected override void SetCpuIrq(bool asserted)
            {
                CpuIrq = asserted;
            }
        }
    }
}
