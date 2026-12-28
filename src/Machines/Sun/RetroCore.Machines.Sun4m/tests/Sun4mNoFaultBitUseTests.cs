//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// Measures whether Sun's own OpenBoot PROM sets the SRMMU No Fault bit on its way to the <c>ok</c> prompt.
    /// </summary>
    /// <remarks>
    /// The CPU side still traps every MMU fault, NF or not. The two documents disagree on
    /// which accesses NF covers:
    ///  - SPARC V8 Appendix H (control register, NF): a fault on ASI 9 traps as usual, a
    ///    fault on any other ASI only updates FSR and FAR.
    ///  - TI TMS390S10 microSPARC Reference Guide 4.0.5.1: with NF set, supervisor
    ///    accesses that fault are not signalled to the processor.
    /// Neither says what a load that faults without trapping returns. So NF is only built
    /// once a real boot is seen to use it; this test is the check. If it fails, NF is on
    /// the boot path and Sun-4m TODO item 1 has to be settled first.
    /// </remarks>
    [TestFixture]
    public class Sun4mNoFaultBitUseTests
    {
        [Test]
        public void SS5_SunPromToOk_NeverSetsNoFault()
        {
            Sun4mSs5Machine machine = new Sun4mSs5Machine();
            new Sun4mSs5PromRun(machine, "ss5").RunToOk();

            TestContext.Out.WriteLine($"[nf] control writes with NF set: {machine.Mmu.NoFaultWrites}");
            TestContext.Out.WriteLine($"[nf] faults while NF set: {machine.Mmu.FaultsWhileNoFault}");
            TestContext.Out.WriteLine($"[nf] control register now 0x{machine.Mmu.ProcessorControl:X8}");

            Assert.That(machine.Mmu.NoFaultWrites, Is.EqualTo(0L),
                "The PROM sets NF, so the No Fault behaviour is on the boot path (Sun-4m TODO item 1)");
        }

        [Explicit("Diagnostic dump of the first instructions of a Sun PROM")]
        [TestCase("ss5", "ss5.bin")]
        [TestCase("lx", "lx.bin")]
        [TestCase("ss20", "ss20_v2.25_rom")]
        public void SunProm_DumpFirstSteps(string configId, string promFile)
        {
            string promPath = Path.Combine(
                RetroCore.Abstractions.Paths.RetroCorePaths.ResolveUserDataRoot(),
                "Machines", "Sun4m", "ROMs", promFile);
            byte[] prom = File.ReadAllBytes(promPath);
            MachineBase machine = configId switch
            {
                "ss5" => new Sun4mSs5Machine(prom),
                "lx" => new Sun4mLxMachine(prom),
                "ss20" => new Sun4mMachine(configId, prom),
                _ => throw new ArgumentException(configId),
            };
            RetroCore.CPU.SPARC.SPARCCpu cpu = (RetroCore.CPU.SPARC.SPARCCpu)machine.Cpu;
            machine.Reset();

            for (int i = 0; i < 400 && cpu.State.HaltedFlag == 0; i++)
            {
                uint pc = cpu.State.PC;
                uint off = pc & ((uint)prom.Length - 1);   // the PROM runs at 0 in boot mode and at 0xFFD00000 after
                uint word = off + 3 < (uint)prom.Length
                    ? (uint)((prom[off] << 24) | (prom[off + 1] << 16) | (prom[off + 2] << 8) | prom[off + 3])
                    : 0xDEADBEEFu;
                string text = RetroCore.CPU.SPARC.InstructionFormatter.Disassemble(pc, word);
                machine.Run(1);
                TestContext.Out.WriteLine(
                    $"{i,3} {pc:X8} {word:X8} {text,-36} -> PC {cpu.State.PC:X8} PSR {cpu.State.PSR:X8} " +
                    $"TBR {cpu.State.TBR:X8} " + MmuText(machine));
            }
        }

        private static string MmuText(MachineBase machine)
        {
            return machine switch
            {
                Sun4mMicroSparc2Machine ss5 => $"MMU {ss5.Mmu.ProcessorControl:X8}",
                Sun4mLxMachine lx => $"MMU {lx.Mmu.ProcessorControl:X8} FSR {lx.Mmu.FaultStatus:X8} FAR {lx.Mmu.FaultAddress:X8}",
                Sun4mMachine general => $"MMU {general.Mmu.ControlRegister:X8} FSR {general.Mmu.FaultStatus:X8} FAR {general.Mmu.FaultAddress:X8}",
                _ => string.Empty,
            };
        }

        /// <summary>
        /// Diagnostic: runs a Sun PROM for a fixed number of instructions and reports where it ends
        /// and what it printed on ttya. Used to find what the SS20 PROM (SuperSPARC) needs that the
        /// machine does not have.
        /// </summary>
        [Test]
        [Explicit("Diagnostic run of the SPARCstation 20 PROM")]
        public void Ss20Prom_RunsAndReportsWhereItEnds()
        {
            string promPath = Path.Combine(
                RetroCore.Abstractions.Paths.RetroCorePaths.ResolveUserDataRoot(),
                "Machines", "Sun4m", "ROMs", "ss20_v2.25_rom");
            Assert.That(File.Exists(promPath), Is.True, "SS20 PROM not found at " + promPath);

            byte[] prom = File.ReadAllBytes(promPath);
            Sun4mMachine machine = new Sun4mMachine("ss20", prom);
            StringBuilder ttya = new StringBuilder();
            machine.SccConsole.OnChannelATransmit += b =>
            {
                if ((b >= 0x20 && b < 0x7F) || b == (byte)'\n' || b == (byte)'\r')
                {
                    ttya.Append((char)b);
                }
            };
            machine.Reset();

            const long Budget = 60_000_000;
            const int Tail = 48;
            uint[] tailPc = new uint[Tail];
            long executed = 0;
            while (executed < Budget && machine.Sparc.State.HaltedFlag == 0)
            {
                tailPc[executed % Tail] = machine.Sparc.State.PC;
                machine.Step();
                executed++;
                if ((executed % 50_000_000) == 0)
                {
                    TestContext.Out.WriteLine($"{executed:N0} instructions, PC 0x{machine.Sparc.State.PC:X8}, ttya {ttya.Length} chars");
                }
            }

            TestContext.Out.WriteLine(
                $"ended after {executed:N0} instructions, halted={machine.Sparc.State.HaltedFlag != 0}, "
                + $"PC 0x{machine.Sparc.State.PC:X8} TBR 0x{machine.Sparc.State.TBR:X8} PSR 0x{machine.Sparc.State.PSR:X8} "
                + $"MMU 0x{machine.Mmu.ControlRegister:X8} FSR 0x{machine.Mmu.FaultStatus:X8} FAR 0x{machine.Mmu.FaultAddress:X8}");
            TestContext.Out.WriteLine("ttya: " + ttya);

            // The last Tail instructions in order, so a polling loop shows what it polls.
            for (int k = 0; k < Tail; k++)
            {
                uint pc = tailPc[(executed + k) % Tail];
                uint off = pc - 0xFFD0_0000u;
                uint word = off + 3 < (uint)prom.Length
                    ? (uint)((prom[off] << 24) | (prom[off + 1] << 16) | (prom[off + 2] << 8) | prom[off + 3])
                    : 0u;
                TestContext.Out.WriteLine($"tail {pc:X8} {word:X8} {RetroCore.CPU.SPARC.InstructionFormatter.Disassemble(pc, word)}");
            }
        }

        internal static bool EndsWithOkPrompt(StringBuilder text)
        {
            int n = text.Length;
            while (n > 0 && text[n - 1] == ' ')
            {
                n--;
            }
            return n >= 2 && text[n - 2] == 'o' && text[n - 1] == 'k';
        }
    }
}
