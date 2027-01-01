//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


using System.IO;
using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Perf;
using RetroCore.CPU.ND100;
using RetroCore.Common;
using RetroCore.SystemBus;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// How many instructions a second the ND-100 processor runs, and what a stop on a register costs.
    /// </summary>
    /// <remarks>
    /// The results go to the processor package's <c>perf/perf-history.jsonl</c>. Only the floor of
    /// 1,000,000 instructions a second without a stop fails the test; it is compared with the speed
    /// by the thread's own processor time, so other programs on the computer do not fail it.
    /// The floor is applied in a Release build only; a Debug build prints its speed.
    /// </remarks>
    [TestFixture]
    [Category("Performance")]
    [NonParallelizable]
    public sealed class ND100SpeedTests
    {
        private const int Instructions = 2_000_000;

        // Until .NET has made its fast code of the loop; with less the first case comes out much too slow.
        private const int WarmUp = 20_000_000;
        private const double Floor = 1_000_000.0;
        private const uint Start = 0x200;

        // 1000: LDA 1020; ADD 1020; STA 1021; SAX 5; COPY SA DT; AAX 1; SHT 3; JMP 1000.
        private static readonly ushort[] s_mix =
        {
            0x4810, 0x600F, 0x080F, 0xF305, 0xCC6E, 0xF701, 0xD803, 0xA8F9,
        };

        [TestCase("InstructionMix", false)]
        [TestCase("InstructionMixValueStop", true)]
        public void InstructionsPerSecond_AreRecorded(string name, bool stopOnAValue)
        {
            Numeric.NumericPresentation before = Numeric.currentNumericPresentation;
            try
            {
                byte[] memory = new byte[0x20000];
                for (int i = 0; i < s_mix.Length; i++)
                {
                    memory[(Start + i) * 2] = (byte)(s_mix[i] >> 8);
                    memory[(Start + i) * 2 + 1] = (byte)s_mix[i];
                }
                RetroCore.SystemBus.SystemBus bus = new MachineBuilder().Memory().Ram(0, (uint)memory.Length - 1, memory, "RAM").Build();
                CpuND100 cpu = new CpuND100(bus);
                Registers regs = (Registers)cpu.CpuRegisters;
                regs.PC = Start;
                if (stopOnAValue)
                {
                    int id = cpu.ArmRegisterWatch(new RegisterWatch
                    {
                        RegisterName = "L",
                        Read = _ => regs.currentRegisters.L,
                        Mask = ulong.MaxValue,
                        Mode = RegisterWatchMode.ValueMatch,
                        Op = RegisterWatchOp.Eq,
                        Target = 0x1234,
                    });
                    Assert.That(id, Is.GreaterThanOrEqualTo(0));
                }

                string folder = PerfRecorder.ResolvePerfFolder(Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory,
                    "..", "..", "..", "..", "..", "..", "..", "CPU", "RetroCore.CPU.ND100")));
                PerfRunOutcome outcome = PerfHarness.RunAndRecord("RetroCore.CPU.ND100", "ND100CX", name, folder, () => cpu.ExecuteOne(), Instructions, WarmUp);
                // The floor is compared with the speed by the processor time of this thread (the middle
                // one of five windows). The wall clock figure, which goes to the history, also has the
                // time other programs took from this one: on a busy computer it fell under the floor
                // with nothing wrong in the processor.
                double perSecond = outcome.MiddlePerSecond;
                TestContext.Out.WriteLine(name + ": " + perSecond.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " instructions a second by the thread's time, "
                    + outcome.Result.InstructionsPerSecond.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " by the wall clock");
                Assert.That(regs.PC, Is.InRange(Start, Start + (uint)s_mix.Length), "it left the loop");
#if DEBUG
                // A Debug build is not optimised: it runs at about the floor (0.6 to 1.5 million measured,
                // against 6 to 7 million for a Release build), so its speed is printed and not judged.
                TestContext.Out.WriteLine(name + ": a Debug build, the floor is not applied");
#else
                if (!stopOnAValue) Assert.That(perSecond, Is.GreaterThan(Floor));
#endif
            }
            finally
            {
                Numeric.currentNumericPresentation = before;
            }
        }
    }
}
