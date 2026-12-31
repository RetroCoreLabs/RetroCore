//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// The picture, the speaker and the tape of every Apple II run by the CPU's clock, as on the board.
    /// </summary>
    /// <remarks>
    /// <para>The numbers, from Apple's manuals:</para>
    /// <list type="bullet">
    /// <item><description>master crystal 14.31818 MHz, a CPU cycle is 14 of its periods (Apple IIe Technical Reference
    /// Manual, page 162 and table 7-5);</description></item>
    /// <item><description>a line is 65 cycles and a picture 262 lines (the same, pages 174 and 175);</description></item>
    /// <item><description>the last cycle of each line is 140 ns longer, two periods of the crystal, in all Apple II
    /// computers (Apple IIgs Hardware Reference, chapter 2; Apple IIc Technical Reference Manual,
    /// page 270).</description></item>
    /// </list>
    /// <para>A line is then 65 x 14 + 2 = 912 periods, and a second holds 14,318,180 x 65 / 912 = 1,020,484 cycles.</para>
    /// <para>The tests write their own program, so they need no ROM file.</para>
    /// </remarks>
    [TestFixture]
    public sealed class AppleIITimeTests
    {
        private const double CyclesPerSecond = 14_318_180.0 * 65 / 912;
        private const int CyclesPerPicture = 65 * 262;
        private const ushort Program = 0x0300;

        private static readonly AppleIIModel[] Models = Enum.GetValues<AppleIIModel>();

        /// <summary>The scheduler's time and the CPU's cycles are the same.</summary>
        [TestCaseSource(nameof(Models))]
        public void OneSchedulerTick_IsOneCpuCycle(AppleIIModel model)
        {
            AppleIIMachine machine = Playing(model);
            long ticks = machine.DeviceScheduler!.CurrentTick;

            long cycles = RunSeconds(machine, 1);

            Assert.That(machine.DeviceScheduler.CurrentTick - ticks, Is.EqualTo(cycles));
            Assert.That(machine.CpuClockHz, Is.EqualTo(CyclesPerSecond).Within(0.5));
        }

        /// <summary>
        /// A card is read and written in the last cycle of an LDA or STA absolute, with three gone by, so the
        /// disk has turned for as long as on the real board.
        /// </summary>
        [TestCaseSource(nameof(Models))]
        public void ACard_IsReadAndWrittenInTheLastCycleOfTheInstruction(AppleIIModel model)
        {
            AppleIIMachine machine = AppleIIBasic.Create(model);
            TimeNotingCard card = new TimeNotingCard(machine);
            machine.InstallCard(5, card);
            byte[] code = { 0xAD, 0xD0, 0xC0, 0x8D, 0xD1, 0xC0 };    // LDA $C0D0, STA $C0D1
            for (int i = 0; i < code.Length; i++) machine.Bus.WriteMemory((uint)(Program + i), code[i]);
            machine.MOS6502.Registers.State.PC = Program;
            long start = machine.DeviceScheduler!.CurrentTick;

            machine.Run(2);

            Assert.That(card.ReadAt - start, Is.EqualTo(3), "read");
            Assert.That(card.WrittenAt - start, Is.EqualTo(4 + 3), "written");
            Assert.That(machine.DeviceScheduler.CurrentTick - start, Is.EqualTo(8));
        }

        private sealed class TimeNotingCard : IAppleIICard
        {
            private readonly AppleIIMachine _machine;
            public long ReadAt;
            public long WrittenAt;

            public TimeNotingCard(AppleIIMachine machine) => _machine = machine;

            public string Name => "Test";
            public byte[]? SlotRom => null;
            public byte[]? ExpansionRom => null;

            public byte ReadIo(byte reg, byte openBus)
            {
                ReadAt = _machine.DeviceScheduler!.CurrentTick;
                return 0;
            }

            public byte PeekIo(byte reg) => 0;
            public void WriteIo(byte reg, byte value) => WrittenAt = _machine.DeviceScheduler!.CurrentTick;
            public void Reset() { }
        }

        /// <summary>A picture is made each 65 x 262 cycles, 59.92 in a second.</summary>
        [TestCaseSource(nameof(Models))]
        public void AMinute_HasThePicturesOfTheVideoCounters(AppleIIModel model)
        {
            AppleIIMachine machine = Playing(model);
            long before = (long)machine.Video.GetDisplayStatistics().FrameCount;

            long cycles = RunSeconds(machine, 60);

            Assert.That((long)machine.Video.GetDisplayStatistics().FrameCount - before,
                Is.EqualTo((double)cycles / CyclesPerPicture).Within(1.0));
        }

        /// <summary>
        /// Bit 7 of $C019 of the IIe is low in the 70 blank lines of each picture and high in the 192 that
        /// are shown (Apple IIe Technical Reference Manual, page 175: lines 192 to 261 are blank, and a
        /// program changes the picture while the value is below 128). The picture is drawn when the blank
        /// lines are over, so a change made in them is whole on the screen.
        /// </summary>
        [TestCase(AppleIIModel.AppleIIe)]
        [TestCase(AppleIIModel.AppleIIeEnhanced)]
        public void VerticalBlanking_IsLowInTheBlankLines(AppleIIModel model)
        {
            AppleIIMachine machine = Playing(model);
            RunToBlanking(machine, true);
            RunToBlanking(machine, false);
            long start = machine.Cpu.TotalCycles;
            long pictures = (long)machine.Video.GetDisplayStatistics().FrameCount;

            RunToBlanking(machine, true);
            long shown = machine.Cpu.TotalCycles - start;
            Assert.That((long)machine.Video.GetDisplayStatistics().FrameCount, Is.EqualTo(pictures), "not drawn yet");
            RunToBlanking(machine, false);
            long blank = machine.Cpu.TotalCycles - start - shown;

            // An instruction of the program takes up to 4 cycles.
            Assert.That(shown, Is.EqualTo(192 * 65).Within(4), "cycles of the lines that are shown");
            Assert.That(blank, Is.EqualTo(70 * 65).Within(4), "cycles of the blank lines");
            Assert.That((long)machine.Video.GetDisplayStatistics().FrameCount, Is.EqualTo(pictures + 1), "drawn after the blank lines");
        }

        /// <summary>The Apple ][ and ][+ have no register at $C019.</summary>
        [Test]
        public void VerticalBlanking_IsNotReportedByTheAppleIIPlus()
        {
            AppleIIMachine machine = Playing(AppleIIModel.AppleIIPlus);
            for (int i = 0; i < 8000; i++)
            {
                machine.Run(1);
                Assert.That(machine.Bus.ReadMemory(0xC019), Is.Zero);
            }
        }

        /// <summary>
        /// The speaker gives 44,100 samples a second, and a program that turns the cone over each 508 cycles
        /// makes a tone of 1,020,484 / 1016 = 1004 Hz.
        /// </summary>
        [TestCaseSource(nameof(Models))]
        public void ToneOfAProgram_HasTheRightPitch(AppleIIModel model)
        {
            AppleIIMachine machine = Playing(model);
            SampleCounter sound = new SampleCounter();
            machine.Speaker.RegisterWithSoundMixer(sound);

            long cycles = RunSeconds(machine, 10);

            Assert.That(sound.Samples, Is.EqualTo(cycles * 44_100.0 / CyclesPerSecond).Within(1.0), "samples");
            double hertz = sound.Turns / 2.0 * 44_100 / sound.Samples;
            Assert.That(hertz, Is.EqualTo(CyclesPerSecond / 1016).Within(0.1), "hertz");
        }

        /// <summary>The reset button does not stop a tape: time goes on. Nor does switching off and on.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void TapeGoesOnAfterAReset(bool power)
        {
            AppleIIMachine machine = Playing(AppleIIModel.AppleIIPlus);
            RunSeconds(machine, 2);
            machine.Cassette.MountPayload(new byte[] { 0x00 });
            Assert.That(machine.Cassette.ReadInput(), Is.Zero);

            if (power) machine.ColdReset();
            else machine.Reset();
            WriteProgram(machine);
            machine.Run(300);    // about 1000 cycles; the tape's first half wave is 665

            Assert.That(machine.Cassette.ReadInput(), Is.EqualTo(0x80));
        }

        /// <summary>At a breakpoint the machine is paused, and no time goes by.</summary>
        [Test]
        public void Breakpoint_PausesTheMachine()
        {
            AppleIIMachine machine = Playing(AppleIIModel.AppleIIPlus);
            machine.Cpu.Debugger = new OneBreakpoint(Program + 3);
            long ticks = machine.DeviceScheduler!.CurrentTick;

            Assert.That(machine.Run(1000), Is.EqualTo(1));

            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Paused));
            Assert.That(machine.DeviceScheduler.CurrentTick - ticks, Is.EqualTo(4), "LDA absolute");
        }

        /// <summary>The instruction that hits a data breakpoint has run, so its time goes by for the display and sound too.</summary>
        [Test]
        public void DataBreakpoint_LosesNoTime() => BreakpointCheck.DataBreakpointLosesNoTime(Playing(AppleIIModel.AppleIIPlus));

        /// <summary>A data breakpoint on a plain address stops the machine, with a 6502 and with a 65C02.</summary>
        [TestCase(AppleIIModel.AppleIIPlus)]
        [TestCase(AppleIIModel.AppleIIeEnhanced)]
        public void DataBreakpoint_StopsAtTheProgramsAddress(AppleIIModel model)
        {
            AppleIIMachine machine = Playing(model);
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Cpu, LogicalAccessProgram.For6502(Program, 0x2000));
            DataBreakpointFormsCheck.Run(machine, machine.Cpu, AccessLoop.For6502(Program, 0x2000, 0xC030, 0x00));
        }

        [TestCase(AppleIIModel.AppleIIPlus)]
        [TestCase(AppleIIModel.AppleIIeEnhanced)]
        public void ABreakpoint_StopsTheWholeMachine(AppleIIModel model)
        {
            MachineBase machine = Playing(model);
            WholeMachineStopsCheck.Run(machine, machine.Cpu, AccessLoop.For6502(Program, 0x2000, 0xC030, 0x00));
        }

        [TestCase(AppleIIModel.AppleIIPlus)]
        [TestCase(AppleIIModel.AppleIIeEnhanced)]
        public void AfterABreakpoint_NothingIsLost(AppleIIModel model)
            => WholeMachineStopsCheck.LosesNothing(() => Playing(model), AccessLoop.For6502(Program, 0x2000, 0xC030, 0x00));

        // A machine with a program that turns the speaker over each 508 cycles.
        private static AppleIIMachine Playing(AppleIIModel model)
        {
            AppleIIMachine machine = AppleIIBasic.Create(model);
            machine.Cpu.TurboMode = true;
            WriteProgram(machine);
            return machine;
        }

        private static void WriteProgram(AppleIIMachine machine)
        {
            byte[] code =
            {
                0xAD, 0x30, 0xC0,    // LDA $C030   4 cycles
                0xA2, 100,           // LDX #100    2
                0xCA,                // DEX         2
                0xD0, 0xFD,          // BNE         3, the last time 2
                0x4C, 0x00, 0x03,    // JMP $0300   3
            };
            for (int i = 0; i < code.Length; i++) machine.Bus.WriteMemory((uint)(Program + i), code[i]);
            machine.MOS6502.Registers.State.PC = Program;
        }

        // Runs an instruction at a time until $C019 says blanking or not. A picture is about 6800
        // instructions of the program.
        private static void RunToBlanking(AppleIIMachine machine, bool blanking)
        {
            for (int i = 0; i < 20_000; i++)
            {
                if ((machine.Bus.ReadMemory(0xC019) < 0x80) == blanking) return;
                machine.Run(1);
            }
            Assert.Fail("$C019 did not change within two pictures");
        }

        private static long RunSeconds(AppleIIMachine machine, int seconds)
        {
            long start = machine.Cpu.TotalCycles;
            while (machine.Cpu.TotalCycles - start < seconds * CyclesPerSecond) machine.Run(1000);
            return machine.Cpu.TotalCycles - start;
        }

        // Counts the samples, and how often the cone turned over.
        private sealed class SampleCounter : ISoundMixer
        {
            private float _last;

            public long Samples { get; private set; }

            public long Turns { get; private set; }

            public int SampleRate => 44_100;

            public void PushSample(ISoundChip chip, float sample)
            {
                Samples++;
                if (sample * _last < 0) Turns++;
                if (sample != 0) _last = sample;
            }

            public void Render(float[] outputBuffer, int offset, int frameCount)
            {
            }
        }

        // A debugger with one breakpoint.
        private sealed class OneBreakpoint : IDebuggerHost
        {
            private readonly uint _address;

            public OneBreakpoint(uint address)
            {
                _address = address;
            }

            public bool ShouldBreak(uint pc) => pc == _address;

            public void OnInstructionExecuted(uint pc, InstructionFlags flags)
            {
            }
        }
    }
}
