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
    /// Executes REAL operand-carrying macro instructions through the B30 microcode: the
    /// one-word LOADT implementation (entry 000206) with the OR-logic resolving constant,
    /// register and memory operands, chained by its own G,OOPS.
    /// </summary>
    [TestFixture]
    public class MacroOperandTests
    {
        private const int NoopEntry = 130;   // octal 000202 - a lone G,OOPS word
        private const uint Program = 0x5000;

        /// <summary>
        /// Runs until the program falls off its end (the fetch of the 0x00 byte after the
        /// last instruction throws "no entry" - the expected terminator for these tests).
        /// </summary>
        private static void RunProgram(CpuND5000UC cpu, int maxTicks)
        {
            try
            {
                cpu.Run(maxTicks);
                Assert.Fail("program must terminate by fetching the unmapped end byte");
            }
            catch (System.InvalidOperationException ex)
            {
                Assert.That(ex.Message, Does.Contain("no entry"), ex.Message);
            }
        }

        private static CpuND5000UC CreateRunner(out ArrayMicroMemory mem)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            cpu.Regs.P = Program;
            // Enter macro execution through the real NOOP word: its G,OOPS dispatches the
            // first program instruction.
            cpu.State.Mpc = NoopEntry;
            return cpu;
        }

        /// <summary>
        /// <c>W1 := 42:S</c> - a short-constant operand resolved by ORA,OP straight into
        /// the instruction-decoded destination register X1. Per ND-500 Ref Manual Table 13 the 6-bit
        /// :S constant is SIGN-extended for all data types: 42 = 0x2A (bit 5 set) is -22, so
        /// X1 := 0xFFFFFFEA. (42 is NOT representable as a positive 6-bit :S constant - the max
        /// positive :S value is 31; 32..63 are -32..-1. Was 42u, the microword's old unsigned bug.)
        /// </summary>
        [Test]
        public void LoadW1_FromShortConstant()
        {
            CpuND5000UC cpu = CreateRunner(out _);
            cpu.Memory!.Write(Program, 1, 0x0C); // W1 :=
            cpu.Memory.Write(Program + 1, 1, 42); // constant :S = 0x2A = -22 (sign-extended)
            cpu.Memory.Write(Program + 2, 1, 0x03); // NOOP

            RunProgram(cpu, 50);

            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(0xFFFFFFEAu), "X1 := sign_ext(42:S = 0x2A = -22) = 0xFFFFFFEA");
        }

        /// <summary>
        /// <c>W2 := R1</c> - a register operand: ORA,OP reads R1 (X1), ORD,IN writes R2 (X2),
        /// and the OCA suppresses the memory access entirely.
        /// </summary>
        [Test]
        public void LoadW2_FromRegisterR1()
        {
            CpuND5000UC cpu = CreateRunner(out _);
            cpu.Regs.Wrf[0] = 0xCAFE; // X1
            cpu.Memory!.Write(Program, 1, 0x0D);     // W2 :=
            cpu.Memory.Write(Program + 1, 1, 0xD0);  // register R1
            cpu.Memory.Write(Program + 2, 1, 0x03);  // NOOP

            RunProgram(cpu, 50);

            Assert.That(cpu.Regs.Wrf[1], Is.EqualTo(0xCAFEu), "X2 := X1");
        }

        /// <summary>
        /// <c>W1 := B.5</c> - a local :S memory operand: the OCA computes ea = B + 5*4 and
        /// the entry word's READ loads it in the same cycle.
        /// </summary>
        [Test]
        public void LoadW1_FromLocalBRelative()
        {
            CpuND5000UC cpu = CreateRunner(out ArrayMicroMemory mem);
            cpu.Regs.B = 0x6000;
            mem.Write(0x6000 + 20, 4, 0xDEADBEEF);
            cpu.Memory!.Write(Program, 1, 0x0C);         // W1 :=
            cpu.Memory.Write(Program + 1, 1, 0x40 | 5);  // local :S, d = 5
            cpu.Memory.Write(Program + 2, 1, 0x03);      // NOOP

            RunProgram(cpu, 50);

            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(0xDEADBEEFu), "X1 := mem[B + 5*4]");
        }

        /// <summary>
        /// <c>W1 + 3:S</c> - real integer ADD (entry 000267): ORB,IN supplies the register,
        /// ORA,OP the operand, ORD,IN the write-back. Opcode block layout
        /// ndix-layout-derived [D].
        /// </summary>
        [Test]
        public void AddW1_Constant()
        {
            CpuND5000UC cpu = CreateRunner(out _);
            cpu.Regs.Wrf[0] = 5; // X1
            cpu.Memory!.Write(Program, 1, 0x54);    // W1 +
            cpu.Memory.Write(Program + 1, 1, 3);    // constant :S
            cpu.Memory.Write(Program + 2, 1, 0x03); // NOOP

            RunProgram(cpu, 50);

            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(8u), "X1 := 5 + 3 via the real ADD microcode");
        }

        /// <summary>
        /// <c>W2 + B.4</c> - ADD with a memory operand through the OCA effective address.
        /// </summary>
        [Test]
        public void AddW2_Memory()
        {
            CpuND5000UC cpu = CreateRunner(out ArrayMicroMemory mem);
            cpu.Regs.Wrf[1] = 100; // X2
            cpu.Regs.B = 0x6000;
            mem.Write(0x6000 + 16, 4, 23);
            cpu.Memory!.Write(Program, 1, 0x55);        // W2 + (word add, variant 2; 0x5D is D2 double)
            cpu.Memory.Write(Program + 1, 1, 0x40 | 4); // local :S, d = 4
            cpu.Memory.Write(Program + 2, 1, 0x03);     // NOOP

            RunProgram(cpu, 50);

            Assert.That(cpu.Regs.Wrf[1], Is.EqualTo(123u), "X2 := 100 + mem[B+16]");
        }

        /// <summary>
        /// <c>W ADD2 R1, 7:S</c> - the TWO-operand ADD2 (entry 000271, three microwords):
        /// operand 1 read + EA1SAVE + G,OPS advance, operand 2 add, and the OR,N-deferred
        /// ORD,OP1 write-back to operand 1 (a register here).
        /// </summary>
        [Test]
        public void Add2_RegisterDest_ConstantSource()
        {
            CpuND5000UC cpu = CreateRunner(out _);
            cpu.Regs.Wrf[0] = 30; // X1 = R1
            cpu.Memory!.Write(Program, 1, 0x53);    // W ADD2
            cpu.Memory.Write(Program + 1, 1, 0xD0); // operand 1: register R1 (dest)
            cpu.Memory.Write(Program + 2, 1, 7);    // operand 2: constant :S (src)
            cpu.Memory.Write(Program + 3, 1, 0x03); // NOOP

            RunProgram(cpu, 60);

            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(37u), "R1 := R1 + 7 via real ADD2");
        }

        /// <summary>
        /// <c>W ADD2 B.4, 5:S</c> - ADD2 with a MEMORY destination: the write-back goes to
        /// operand 1's effective address via ORD,OP1 (read-modify-write of mem[B+16]).
        /// </summary>
        [Test]
        public void Add2_MemoryDest_ConstantSource()
        {
            CpuND5000UC cpu = CreateRunner(out ArrayMicroMemory mem);
            cpu.Regs.B = 0x6000;
            mem.Write(0x6000 + 16, 4, 1000);
            cpu.Memory!.Write(Program, 1, 0x53);        // W ADD2
            cpu.Memory.Write(Program + 1, 1, 0x40 | 4); // operand 1: local :S d=4 (dest)
            cpu.Memory.Write(Program + 2, 1, 5);        // operand 2: constant :S (src)
            cpu.Memory.Write(Program + 3, 1, 0x03);     // NOOP

            RunProgram(cpu, 60);

            Assert.That(mem.Read(0x6000 + 16, 4), Is.EqualTo(1005u), "mem[B+16] += 5 via real ADD2");
        }

        /// <summary>
        /// <c>W GO +9</c> - unconditional relative branch through JUMPEND@000541
        /// (TBC,NPCREL): skips a poison instruction; the displacement is NPC-relative
        /// (NPC = the branch instruction's start).
        /// </summary>
        [Test]
        public void Go_SkipsPoisonInstruction()
        {
            CpuND5000UC cpu = CreateRunner(out _);
            IMicroMemory m = cpu.Memory!;
            // 0x5000: W1 := 1          (0C 01)
            // 0x5002: W GO +9          (C2 00 00 00 09) -> target 0x5002 + 9 = 0x500B
            // 0x5007: W1 := 0x63 poison (0C CD 63) + NOOP pad
            // 0x500B: W1 + 2           (54 02) -> X1 = 3
            m.Write(0x5000, 1, 0x0C); m.Write(0x5001, 1, 1);
            m.Write(0x5002, 1, 0xC2); m.Write(0x5003, 4, 9);
            m.Write(0x5007, 1, 0x0C); m.Write(0x5008, 1, 0xCD); m.Write(0x5009, 1, 0x63);
            m.Write(0x500A, 1, 0x03);
            m.Write(0x500B, 1, 0x54); m.Write(0x500C, 1, 2);
            m.Write(0x500D, 1, 0x03);

            RunProgram(cpu, 60);

            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(3u), "GO skipped the poison := 0x63");
        }

        /// <summary>
        /// <c>IF = GO +d</c> (IFEQL, G,OOPS,T + ABR,NPCREL): taken when main-status Z is
        /// set, sequential when clear - both directions exercised.
        /// </summary>
        [Test]
        public void IfEqual_BranchesOnMainStatusZ()
        {
            static CpuND5000UC Build(int zro, out ArrayMicroMemory mem)
            {
                CpuND5000UC cpu = new CpuND5000UC();
                cpu.Cs.LoadImage(Path.Combine(
                    TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
                mem = new ArrayMicroMemory(256 * 1024);
                cpu.Memory = mem;
                cpu.Regs.P = Program;
                cpu.State.Mpc = NoopEntry;
                cpu.Regs.Zro = zro;
                IMicroMemory m = mem;
                // 0x5000: IFEQL +5      (C4 05) -> branch target 0x5000 + 5 = 0x5005
                // 0x5002: W2 := 0x63    (0D CD 63) - executes only on fall-through
                // 0x5005: W1 := 7       (0C 07)   - both paths converge here
                m.Write(0x5000, 1, 0xC4); m.Write(0x5001, 1, 5);
                m.Write(0x5002, 1, 0x0D); m.Write(0x5003, 1, 0xCD); m.Write(0x5004, 1, 0x63);
                m.Write(0x5005, 1, 0x0C); m.Write(0x5006, 1, 7);
                m.Write(0x5007, 1, 0x03);
                return cpu;
            }

            CpuND5000UC takenCpu = Build(1, out _);
            RunProgram(takenCpu, 60);
            Assert.That(takenCpu.Regs.Wrf[0], Is.EqualTo(7u), "Z set -> branch taken, reached := 7");
            Assert.That(takenCpu.Regs.Wrf[1], Is.EqualTo(0u), "Z set -> fall-through W2 := skipped");

            CpuND5000UC fallCpu = Build(0, out _);
            RunProgram(fallCpu, 60);
            Assert.That(fallCpu.Regs.Wrf[1], Is.EqualTo(0x63u), "Z clear -> fall-through executed W2 :=");
            Assert.That(fallCpu.Regs.Wrf[0], Is.EqualTo(7u), "then converged at := 7");
        }

        /// <summary>
        /// A three-instruction program chained purely by the microcode's own G,OOPS words:
        /// constant load, register copy, halfword-constant load with byte-width masking.
        /// </summary>
        [Test]
        public void InstructionSequence_ChainsThroughGoops()
        {
            CpuND5000UC cpu = CreateRunner(out _);
            IMicroMemory m = cpu.Memory!;
            uint p = Program;
            m.Write(p++, 1, 0x0C); m.Write(p++, 1, 7);      // W1 := 7
            m.Write(p++, 1, 0x0D); m.Write(p++, 1, 0xD0);   // W2 := R1
            m.Write(p++, 1, 0x04); m.Write(p++, 1, 0xCD);   // BY1 := 0x99:B
            m.Write(p++, 1, 0x99);
            m.Write(p++, 1, 0x03);                          // NOOP

            RunProgram(cpu, 50);

            Assert.That(cpu.Regs.Wrf[1], Is.EqualTo(7u), "X2 got the copied 7");
            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(0x99u), "X1 := 0x99 byte load (width-masked)");
        }
    }
}
