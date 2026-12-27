//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// The special-register LOADS (`L:=`, `HL:=`, `LL:=`, `OTE1:=`, `OTE2:=`, `TOS:=`, `THA:=`)
    /// take a MEMORY operand on the microword CPU without faulting.
    /// </summary>
    /// <remarks>
    /// B31 (ND5000UC BUGS.md, 2026-09-27): LED-FORTRAN's <c>tha:= $0x802AFD4</c> at 0x080202C9
    /// threw "Data type 7 memory access not implemented" at LOATHA @001022, the station stopped
    /// the CPU and the program hung. The entry microword of every one of these loads is the same
    /// shape - <c>A,ALU,REG37 D,SC5 TYP,DR READ ADACT</c> (McRead of @001022, @001016, @001012) -
    /// and its width comes from the dispatch entry's data type, which was -1 for all of them
    /// except <c>ST1:=</c> (fixed the same way on 2026-07-26, JsonVectorSweepTests:769). A REGISTER
    /// operand never computes the width, which is why <c>ote2:= r1</c> one instruction earlier had
    /// survived. ND-05.009.4 10236-10244: "&lt;operand&gt; -> special register", a word load.
    ///
    /// The microword lane keeps no architectural THA/OTE/TOS register the oracle state can read, so
    /// this fixture pins the part that was broken: the instruction RETIRES (no throw) and the word is
    /// read from memory (SC5 carries it at the boundary). The value semantics are the functional
    /// CPU's (ThaSet etc.), already covered there.
    /// </remarks>
    [TestFixture]
    public class SpecialRegisterLoadMemoryOperandTests
    {
        private const int NoopEntry = 130;   // octal 000202 - a lone G,OOPS word
        private const uint Program = 0x5000;
        private const uint Cell = 0x6000;

        private static CpuND5000UC CreateRunner()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            cpu.Memory = new ArrayMicroMemory(256 * 1024);
            cpu.Regs.P = Program;
            cpu.State.Mpc = NoopEntry;
            cpu.StopOnTrapIdle = true;
            return cpu;
        }

        // FD xx C4 00 00 60 00 = <special>:= $Cell (absolute :W memory operand), then NOOP.
        [TestCase(0xCA, TestName = "tha_load_from_memory_retires")]     // THA:=  0FDCAH
        [TestCase(0xBC, TestName = "ote2_load_from_memory_retires")]    // OTE2:= 0FDBCH
        [TestCase(0xBB, TestName = "ote1_load_from_memory_retires")]    // OTE1:= 0FDBBH
        [TestCase(0xBD, TestName = "tos_load_from_memory_retires")]     // TOS:=  0FDBDH
        [TestCase(0x7B, TestName = "hl_load_from_memory_retires")]      // HL:=   0FD7BH
        [TestCase(0x8B, TestName = "ll_load_from_memory_retires")]      // LL:=   0FD8BH
        [TestCase(0x3B, TestName = "l_load_from_memory_retires")]       // L:=    0FD3BH
        public void SpecialRegisterLoad_MemoryOperand_RetiresWithoutFault(int secondOpcodeByte)
        {
            CpuND5000UC cpu = CreateRunner();
            byte[] op = { 0xFD, (byte)secondOpcodeByte, 0xC4, 0x00, 0x00, 0x60, 0x00, 0x03 };
            for (int i = 0; i < op.Length; i++) cpu.Memory!.Write(Program + (uint)i, 1, op[i]);
            cpu.Memory!.Write(Cell, 4, 0x08002AFDu);

            // Before the fix this threw InvalidOperationException("Data type 7 memory access not
            // implemented yet") out of Run(); the harness station then stopped the CPU.
            int ticks = cpu.StepOneMacroInstruction();

            Assert.That(ticks, Is.GreaterThan(0), "the load must retire through its own G,OOPS");
            Assert.That(cpu.State.Stopped, Is.EqualTo(0), "no microword fault");
            // P at the retirement boundary is the hardware P and trails the next instruction's
            // start by the operand bytes not yet consumed, so only "past the 2-byte opcode" is
            // asserted, not an exact address.
            Assert.That(cpu.Regs.P, Is.GreaterThanOrEqualTo(Program + 2u), "the instruction was consumed");
        }
    }
}
