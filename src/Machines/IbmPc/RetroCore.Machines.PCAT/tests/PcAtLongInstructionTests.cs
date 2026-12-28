//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines;
using RetroCore.CPU.Intelx86;
using RetroCore.Hosting;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// A repeated string instruction does not make a run longer than the host asked for.
    /// </summary>
    /// <remarks>
    /// The run loop counts a repeated instruction as one, however often it repeats. In the memory test
    /// of the Award 286 BIOS one takes up to 44 ms and they fill 98 % of the time (measured
    /// 2026-12-27), so a frame of 17 ms became one of up to 1.9 s: about 7 pictures a second and more
    /// than half of the sound samples missing for the first 30 s after power-on. The processor can
    /// stop between two repetitions - it takes interrupts there (80386 PRM, REP) - so the run can too.
    /// </remarks>
    [TestFixture]
    public class PcAtLongInstructionTests
    {
        /// <summary>The clocks a run may take in the test of the machine alone.</summary>
        private const int RunClocks = 500;

        /// <summary>More than one repetition of any string instruction costs, with its bus waits.</summary>
        private const int MostClocksOfARepetition = 200;

        /// <summary>An instruction that takes this many clocks is a repeated one.</summary>
        private const int LongInstructionClocks = 20_000;

        /// <summary>Which PC/AT a test runs.</summary>
        public enum Model
        {
            /// <summary>The 286 with the Award BIOS.</summary>
            At286,

            /// <summary>The 386 with the DTK BIOS.</summary>
            At386,

            /// <summary>The 486 on the CS4031 board with its own BIOS.</summary>
            At486,
        }

        /// <summary>
        /// Stopping a long instruction again and again on the way changes nothing in what it does.
        /// </summary>
        /// <param name="model">The machine.</param>
        [TestCase(Model.At286)]
        [TestCase(Model.At386)]
        [TestCase(Model.At486)]
        public void Run_EndsInsideALongInstruction_AndTheResultIsTheSame(Model model)
        {
            PcAtMachineBase whole = Build(model);
            PcAtMachineBase parts = Build(model);
            RunToLongInstruction(whole, parts);

            int runs = 0;
            long longest = 0;
            long done = 0;
            while (done == 0 && runs < 1_000_000)
            {
                long from = parts.DeviceScheduler!.CurrentTick;
                parts.RunEndTick = from + RunClocks;
                done = parts.Run(1);
                long took = parts.DeviceScheduler.CurrentTick - from;
                if (took > longest) longest = took;
                runs++;
            }

            parts.RunEndTick = MachineBase.NoRunEnd;
            Assert.That(longest, Is.LessThan(RunClocks + MostClocksOfARepetition), "the longest run, in clocks");
            Assert.That(runs, Is.GreaterThan(LongInstructionClocks / (RunClocks + MostClocksOfARepetition)), "runs for one instruction");
            AssertSame(whole, parts, "after the instruction");

            whole.Run(50_000);
            parts.Run(50_000);
            AssertSame(whole, parts, "50 000 instructions later");
        }

        /// <summary>
        /// Through the memory test the engine makes no frame longer than it should, and the sound
        /// device gets every sample.
        /// </summary>
        /// <param name="model">The machine.</param>
        [TestCase(Model.At286)]
        [TestCase(Model.At386)]
        [TestCase(Model.At486)]
        public void Engine_MemoryTestOfTheBios_MachineMovesEvenlyAndNoSampleIsMissing(Model model)
        {
            const int Frames = 512;
            const double PullMs = 1000.0 * Frames / 44100;
            const double FromMs = 1000.0;
            PcAtMachineBase machine = Build(model);
            IAudioStatistics mixer = (IAudioStatistics)((IAudioMachine)machine).Mixer;
            float[] buffer = new float[Frames * 2];
            double clockHz = machine.DeviceScheduler!.CpuClockSpeed;
            long lastTick = 0;
            long mostTicks = 0;
            long missingBefore = 0;
            long missing = 0;
            EmulationEngine? pulled = null;
            SimulatedClock clock = new SimulatedClock(PullMs, 9000.0, nowMs =>
            {
                pulled!.Audio.Fill(buffer, Frames);
                long tick = machine.DeviceScheduler.CurrentTick;
                if (nowMs < FromMs)
                {
                    missingBefore = mixer.UnderrunCount;
                }
                else if (tick - lastTick > mostTicks)
                {
                    mostTicks = tick - lastTick;
                }

                missing = mixer.UnderrunCount - missingBefore;
                lastTick = tick;
            });

            using EmulationEngine engine = new EmulationEngine { Clock = clock };
            pulled = engine;
            engine.AttachMachine(machine);
            engine.Start();
            bool finished = clock.WaitForEnd(300_000);
            engine.Stop();

            Assert.That(finished, Is.True, "nine seconds of machine time did not run in five minutes");
            Assert.Multiple(() =>
            {
                Assert.That(mostTicks * 1000.0 / clockHz, Is.LessThan(40.0), "the machine's longest step between two pulls 12 ms apart, in ms");
                Assert.That(missing, Is.EqualTo(0), "sound samples missing");
            });
        }

        /// <summary>Builds a machine with the BIOS whose memory test uses long string instructions.</summary>
        /// <param name="model">The machine.</param>
        /// <returns>The machine, after a reset.</returns>
        private static PcAtMachineBase Build(Model model)
        {
            PcAtMachineBase machine;
            switch (model)
            {
                case Model.At286: machine = PcAtTestBios.New286(PcAtTestBios.Award286); break;
                case Model.At386: machine = PcAtTestBios.New386(PcAtTestBios.Dtk386); break;
                default: machine = AmiCs4031Setup.NewBoard(); break;
            }

            machine.Reset();
            return machine;
        }

        /// <summary>
        /// Runs two equal machines up to the same long instruction; the first does it, the second
        /// stands in front of it.
        /// </summary>
        /// <param name="first">The machine that does the instruction.</param>
        /// <param name="second">The machine that is left in front of it.</param>
        private static void RunToLongInstruction(MachineBase first, MachineBase second)
        {
            for (int i = 0; i < 5_000_000; i++)
            {
                long from = first.DeviceScheduler!.CurrentTick;
                first.Run(1);
                if (first.DeviceScheduler.CurrentTick - from > LongInstructionClocks)
                {
                    return;
                }

                second.Run(1);
            }

            Assert.Fail("the BIOS ran no instruction longer than " + LongInstructionClocks + " clocks");
        }

        /// <summary>Checks that two machines have the same registers, clocks and memory.</summary>
        /// <param name="expected">The machine that ran without a limit.</param>
        /// <param name="actual">The machine that ran in parts.</param>
        /// <param name="when">When, for the message.</param>
        private static void AssertSame(PcAtMachineBase expected, PcAtMachineBase actual, string when)
        {
            const int Memory = 0xA0000;
            Assert.That(actual.DeviceScheduler!.CurrentTick, Is.EqualTo(expected.DeviceScheduler!.CurrentTick), "clocks " + when);
            Assert.That(actual.Cpu80x86.TotalCycles, Is.EqualTo(expected.Cpu80x86.TotalCycles), "the processor's clocks " + when);
            Assert.That(actual.Cpu80x86.TotalInstructionsExecuted, Is.EqualTo(expected.Cpu80x86.TotalInstructionsExecuted), "instructions " + when);
            Assert.That(Registers(actual), Is.EqualTo(Registers(expected)), "registers " + when);

            int differs = -1;
            for (int address = 0; address < Memory && differs < 0; address++)
            {
                if (actual.Bus.ReadMemory((uint)address) != expected.Bus.ReadMemory((uint)address)) differs = address;
            }

            Assert.That(differs, Is.EqualTo(-1), "the first byte of memory that differs " + when);
        }

        /// <summary>Writes down a machine's registers.</summary>
        /// <param name="machine">The machine.</param>
        /// <returns>The registers as text.</returns>
        private static string Registers(PcAtMachineBase machine)
        {
            ref CpuState8086 s = ref machine.Cpu80x86.Registers.State;
            return "CS " + s.CS.ToString("X4") + " EIP " + s.EIP.ToString("X8") + " EAX " + s.EAX.ToString("X8")
                + " EBX " + s.EBX.ToString("X8") + " ECX " + s.ECX.ToString("X8") + " EDX " + s.EDX.ToString("X8")
                + " ESI " + s.ESI.ToString("X8") + " EDI " + s.EDI.ToString("X8") + " EBP " + s.EBP.ToString("X8")
                + " ESP " + s.ESP.ToString("X8") + " DS " + s.DS.ToString("X4") + " ES " + s.ES.ToString("X4")
                + " SS " + s.SS.ToString("X4") + " IF " + s.IF;
        }
    }
}
