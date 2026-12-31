//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The trace traps of status register 1: after each instruction (SIT), after a jump (BT) and after a call (CT); ND-05.009.4, 6.5.2, and
    /// 5109 sheet 4, 27F and 27G. Which instructions are jumps is in the "Trap conditions" of each in chapter 13.
    /// </summary>
    [TestFixture]
    public sealed class TraceTrapTests
    {
        private const uint Program = OracleRunner.Program;
        private const uint Local = 0x2000;
        private const uint Target = Program + 0x10;
        private const int TrapEntry = 0x197;                // 000627B
        private const uint Single = (uint)S1Status.SingleInstructionTrap;
        private const uint Branch = (uint)S1Status.BranchTrap;
        private const uint Call = (uint)S1Status.CallTrap;
        private const uint ProcessSwitchDisabled = (uint)S1Status.ProcessSwitchDisable;
        private const uint HardwareBits = 0xC1EE0000;       // 17-19, 21-24, 30 and 31

        private bool _trapped;
        private uint _p;
        private uint _status;

        // Runs the code at the program address, with "5 to W2" everywhere else, until the first trap or the end.
        private void Run(byte[] code, uint enable, OracleState seed, OracleRunner.MemCell[]? memory = null, uint status = 0, int instructions = 2,
            int length = 0x20)
        {
            _trapped = false;
            _status = 0;
            byte[] all = new byte[length];
            for (int i = 0; i < length; i += 2)
            {
                all[i] = 0x0D;
                all[i + 1] = 0x05;
            }

            code.CopyTo(all, 0);
            seed.B = Local;
            try
            {
                OracleRunner.RunMicroOnly(all, seed, memory, null, out _, microCompletions: instructions, budgetOverride: 2000,
                    microSetup: cpu =>
                    {
                        cpu.Regs.Te = enable;
                        cpu.Regs.S1 |= status;
                    },
                    microInspect: cpu => _status = cpu.Regs.S1,
                    microPerTick: cpu =>
                    {
                        if (!_trapped && cpu.ExecCount[TrapEntry] != 0)
                        {
                            _trapped = true;
                            _p = cpu.Regs.P;
                            _status = cpu.Regs.S1;
                        }
                    });
            }
            catch (Exception) when (_trapped)
            {
                // The trap has no handler here: the trap routine reports to the ND-100, which is not there.
            }
        }

        /// <summary>
        /// Every instruction traps when it has ended, with P at the next one.
        /// </summary>
        /// <param name="code">
        /// The instruction.
        /// </param>
        /// <param name="next">
        /// P after it.
        /// </param>
        [TestCase(new byte[] { 0x0C, 0x07 }, Program + 2, Description = "W1 := 7")]
        [TestCase(new byte[] { 0x53, 0x42, 0x01 }, Program + 3, Description = "ADD2 B.8,1")]
        [TestCase(new byte[] { 0xC0, 0x10 }, Target, Description = "GO")]
        public void SingleInstruction(byte[] code, uint next)
        {
            Run(code, Single, new OracleState());
            Assert.That((_trapped, _p, _status & HardwareBits), Is.EqualTo((true, next, Single)));
        }

        private static IEnumerable<TestCaseData> Jumps()
        {
            yield return new TestCaseData(new byte[] { 0xC0, 0x10 }, 0u, Target, true).SetArgDisplayNames("GO:B");
            yield return new TestCaseData(new byte[] { 0xB4, 0xCF, 0x00, 0x00, 0x50, 0x10 }, 0u, Target, true).SetArgDisplayNames("JUMPG");
            yield return new TestCaseData(new byte[] { 0xD0, 0x10 }, 1u, Target, true).SetArgDisplayNames("IF K GO, taken");
            yield return new TestCaseData(new byte[] { 0xD0, 0x10 }, 0u, Program + 2, false).SetArgDisplayNames("IF K GO, not taken");
            yield return new TestCaseData(new byte[] { 0xBF, 0xD0, 0x05, 0x10 }, 0u, Target, true).SetArgDisplayNames("LOOPI, taken");
            yield return new TestCaseData(new byte[] { 0xBF, 0xD0, 0x01, 0x10 }, 0u, Program + 4, false).SetArgDisplayNames("LOOPI, ended");
            yield return new TestCaseData(new byte[] { 0xFD, 0x1D, 0x42, 0x44, 0x10 }, 0u, Program + 5, false).SetArgDisplayNames("LOOPI:D, ended");
            yield return new TestCaseData(new byte[] { 0x80 }, 0u, Target, true).SetArgDisplayNames("RET");
            yield return new TestCaseData(new byte[] { 0x81 }, 0u, Target, true).SetArgDisplayNames("RETK");
            yield return new TestCaseData(new byte[] { 0x82 }, 0u, Target, true).SetArgDisplayNames("RETD");
            yield return new TestCaseData(new byte[] { 0x9D }, 1u, Target, true).SetArgDisplayNames("IF K RET, taken");
            yield return new TestCaseData(new byte[] { 0x9D }, 0u, Program + 1, false).SetArgDisplayNames("IF K RET, not taken");
            yield return new TestCaseData(new byte[] { 0x0C, 0x07 }, 0u, Program + 2, false).SetArgDisplayNames("W1 := 7");
        }

        /// <summary>
        /// A jump traps, with P at the instruction it goes to. A jump that is not taken does not.
        /// </summary>
        /// <param name="code">
        /// The instruction.
        /// </param>
        /// <param name="flag">
        /// K.
        /// </param>
        /// <param name="next">
        /// P after it.
        /// </param>
        /// <param name="traps">
        /// It is a jump.
        /// </param>
        [TestCaseSource(nameof(Jumps))]
        public void Jump(byte[] code, uint flag, uint next, bool traps)
        {
            // The return address and the old B, for the returns.
            OracleRunner.MemCell[] memory = [new OracleRunner.MemCell(Local, 4, 0x6000), new OracleRunner.MemCell(Local + 4, 4, Target)];
            OracleState seed = new OracleState { K = (int)flag, L = Target, Tos = 0x7000 };
            seed.X[0] = 1;
            Run(code, Branch, seed, memory);
            Assert.That(_trapped, Is.EqualTo(traps));
            if (traps)
            {
                Assert.That((_p, _status & HardwareBits), Is.EqualTo((next, Branch)));
            }

            // The single instruction trap shows that the instruction went where it should.
            Run(code, Single, seed, memory);
            Assert.That((_trapped, _p), Is.EqualTo((true, next)));
        }

        /// <summary>
        /// CALL and the entry point instruction it goes to are traced as one: CT comes after both, with P at the first instruction of the
        /// subroutine. A call is not a jump for BT: it is not in its trap conditions (13.7).
        /// </summary>
        /// <param name="enable">
        /// The trap enable register.
        /// </param>
        /// <param name="traps">
        /// It traps.
        /// </param>
        [TestCase(Call, true)]
        [TestCase(Single, true)]
        [TestCase(Branch, false)]
        [TestCase(0u, false)]
        public void AfterACall(uint enable, bool traps)
        {
            // CALL 5100,0 and there ENTS 40
            byte[] code = new byte[0x102];
            Array.Fill(code, (byte)0x03);
            new byte[] { 0xC3, 0x00, 0x00, 0x51, 0x00, 0x00 }.CopyTo(code, 0);
            code[0x100] = 0xB8;
            code[0x101] = 0x28;
            OracleRunner.MemCell[] memory = [new OracleRunner.MemCell(Local + 8, 4, 0x7000)];
            Run(code, enable, new OracleState { Tos = 0xF000 }, memory, instructions: 2, length: 0x140);
            Assert.That(_trapped, Is.EqualTo(traps));
            if (traps)
            {
                Assert.That((_p, _status & HardwareBits), Is.EqualTo((Program + 0x102, enable)));
            }
            else
            {
                Assert.That(_status & HardwareBits, Is.Zero, "the bits are off again when the next instruction starts");
            }
        }

        /// <summary>
        /// While the process switch is disabled the trap waits (6.5.4).
        /// </summary>
        [Test]
        public void ProcessSwitchDisabled_HoldsItBack()
        {
            Run([0x0C, 0x07], Single, new OracleState(), status: ProcessSwitchDisabled);
            Assert.That(_trapped, Is.False);
        }

        private const uint TrapHandlers = 0x3000;           // THA
        private const uint Handler = 0x5200;
        private const uint Counter = 0x2800;

        /// <summary>
        /// "It is possible to step through a program one instruction at a time" (6.5.2). The handler (ENTT, count, RETT) runs once after each
        /// instruction: RETT itself does not trap, and neither does an instruction get past.
        /// </summary>
        [Test]
        public void StepsThroughAProgram()
        {
            OracleState seed = new OracleState { B = Local, Tos = 0x7000 };
            OracleRunner.MemCell[] memory =
            [
                new OracleRunner.MemCell(0x74, 4, Single),                          // OTE in the process context
                new OracleRunner.MemCell(TrapHandlers + 17 * 4, 4, Handler),
                // ENTT 10,20 ; W1 := count ; W1 + 1 ; W1 =: count ; RETT
                new OracleRunner.MemCell(Handler, 4, 0xBC10200C), new OracleRunner.MemCell(Handler + 4, 4, 0xC4000028),
                new OracleRunner.MemCell(Handler + 8, 4, 0x00540120), new OracleRunner.MemCell(Handler + 12, 4, 0xC4000028),
                new OracleRunner.MemCell(Handler + 16, 2, 0x0083),
            ];
            OracleRunner.MemCell[] check = [new OracleRunner.MemCell(Counter, 4, 0)];
            List<uint> stops = [];
            int entries = 0;

            // W1 := 7 ; W1 + 1 ; GO +4 ; W1 + 1 (jumped over) ; W2 := 5 ; W3 := 6
            byte[] program = [0x0C, 0x07, 0x54, 0x01, 0xC0, 0x04, 0x54, 0x01, 0x0D, 0x05, 0x0E, 0x06];

            // Four instructions, each with five in its handler, and the first word of the fifth.
            OracleState after = OracleRunner.RunMicroOnly(program, seed, memory, check, out uint[] cells, microCompletions: 4 * 6,
                microSetup: cpu =>
                {
                    cpu.Regs.Te = Single;
                    cpu.Regs.Al[7] = TrapHandlers;
                },
                budgetOverride: 20000,
                microPerTick: cpu =>
                {
                    if (cpu.ExecCount[TrapEntry] != entries)
                    {
                        entries = cpu.ExecCount[TrapEntry];
                        stops.Add(cpu.Regs.P);
                    }
                });
            Assert.That(stops, Is.EqualTo(new[] { Program + 2, Program + 4, Program + 8, Program + 10 }));
            Assert.That((cells[0], after.X[0], after.X[1]), Is.EqualTo((4u, 8u, 5u)));
        }

        /// <summary>
        /// BP: the breakpoint trap comes before the instruction, so both program counters of the trap are the BP itself (class "I M B", 6.4). The
        /// handler finds them in its frame.
        /// </summary>
        [Test]
        public void Breakpoint()
        {
            const uint Frame = TrapHandlers + 0x100;
            OracleState seed = new OracleState { B = Local, Tos = 0x7000 };
            OracleRunner.MemCell[] memory =
            [
                new OracleRunner.MemCell(0x74, 4, (uint)S1Status.BreakpointInstructionTrap),
                new OracleRunner.MemCell(TrapHandlers + 20 * 4, 4, Handler),
                new OracleRunner.MemCell(Handler, 4, 0xBC10200C), new OracleRunner.MemCell(Handler + 4, 1, 0x1A),     // ENTT 10,20 ; W1 := 26
            ];
            OracleRunner.MemCell[] check = [new OracleRunner.MemCell(Frame + 20, 4, 0), new OracleRunner.MemCell(Frame + 24, 4, 0)];

            // W1 := 7 ; BP ; W2 := 5, and then the two of the handler
            OracleState after = OracleRunner.RunMicroOnly([0x0C, 0x07, 0x02, 0x0D, 0x05], seed, memory, check, out uint[] cells, microCompletions: 4,
                microSetup: cpu =>
                {
                    cpu.Regs.Te = (uint)S1Status.BreakpointInstructionTrap;
                    cpu.Regs.Al[7] = TrapHandlers;
                },
                budgetOverride: 5000);
            Assert.That((cells[0], cells[1], after.X[0]), Is.EqualTo((Program + 2, Program + 2, 26u)));
        }

        /// <summary>
        /// BP without its trap enabled is an illegal instruction code (16.4).
        /// </summary>
        [Test]
        public void Breakpoint_NotEnabled()
        {
            Run([0x02], 0, new OracleState());
            Assert.That((_trapped, _p), Is.EqualTo((true, Program)));
        }

        /// <summary>
        /// ST1 := loads the status register. The mask at 002651B leaves out bits 0-4, 19, 20, 30 and 31, and 002652B keeps the old bits 1, 4, 30 and 31. "Bits
        /// in the range 17 to 25, 27 and 28 will be cleared before the next instruction" (16.11), so they are not compared.
        /// </summary>
        /// <param name="value">
        /// The operand.
        /// </param>
        [TestCase(0xFFFFFFFF)]
        [TestCase(0x1EADBEEFu)]
        [TestCase(0u)]
        public void LoadOfTheStatusRegister(uint value)
        {
            const uint Compared = ~0x1BFE0000u;
            Run([0xFD, 0xB9, 0x42], 0, new OracleState { K = 1 }, [new OracleRunner.MemCell(Local + 8, 4, value)], status: 2, instructions: 1);
            Assert.That(_trapped, Is.False);
            Assert.That(_status & Compared, Is.EqualTo(((value & 0x3FE7FFE0) | 2) & Compared));
        }

        private static uint RunWord(ushort address, uint value, uint status, bool traceIgnored = false)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            cpu.Regs.S1 = status;
            cpu.Regs.TraceIgnored = traceIgnored;
            cpu.Regs.Am[16] = value;                        // AM#20
            cpu.Regs.Al[30] = value;                        // AL#36
            cpu.State.Mpc = address;
            cpu.Tick();
            Assert.That(cpu.Regs.TraceIgnored, Is.False);
            return cpu.Regs.S1;
        }

        /// <summary>
        /// "D,XST1 must be used to set the bits 17-19, 21-24, or 30-31. D,S1 must be used to set the other bits" (NEC-01, 3.17.2). They are
        /// clocked apart: 27F and 26F on 5109 sheet 4 and 20E on sheet 6 by XASTSW, and the others by ASTSW.
        /// </summary>
        [Test]
        public void TheTwoWaysToWriteStatusRegister1()
        {
            const int WritesXst1 = 0x1133;                  // 010463B: A,AM#20 D,XST1
            const int WritesS1 = 0x13BC;                    // 011674B: A,AL#36 D,S1
            Assert.That(RunWord(WritesXst1, 0xFFFFFFFF, 0), Is.EqualTo(HardwareBits));
            Assert.That(RunWord(WritesXst1, 0, 0xFFFFFFFF), Is.EqualTo(~HardwareBits));
            Assert.That(RunWord(WritesS1, 0xFFFFFFFF, 0), Is.EqualTo(~HardwareBits));
            Assert.That(RunWord(WritesS1, 0, 0xFFFFFFFF), Is.EqualTo(HardwareBits));
        }

        /// <summary>
        /// After SBCLR the trace bits and ATF take nothing until they have been clocked once (IGNTR, 27G).
        /// </summary>
        [Test]
        public void TheFirstClockAfterAClear_BringsNothing()
        {
            const uint TraceBits = 0x002E0000;
            Assert.That(RunWord(0x1133, 0xFFFFFFFF, 0, traceIgnored: true), Is.EqualTo(HardwareBits & ~TraceBits));
        }
    }
}
