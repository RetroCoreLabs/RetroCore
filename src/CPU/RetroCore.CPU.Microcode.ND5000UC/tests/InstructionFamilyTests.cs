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
    /// Executes additional REAL instruction families through the B30 microcode: unary
    /// register ops (NEG, INV, CLR), logic ops (OR, XOR), operand read-modify-write
    /// (INCR, DECR, STZ), flag-setting compares (COMP, TEST) paired with the signed
    /// conditional-branch family, and the byte/halfword GO displacement widths.
    /// </summary>
    /// <remarks>
    /// Opcode block assignments carry the dispatch map's evidence grades: the labe-backed
    /// entries are [V], the ndix-layout-derived block positions are [D] - a wrong [D]
    /// assignment surfaces here as a wrong result, which is exactly what these tests are
    /// for.
    /// </remarks>
    [TestFixture]
    public class InstructionFamilyTests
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
            cpu.State.Mpc = NoopEntry;
            return cpu;
        }

        /// <summary>
        /// <c>W1 NEG</c> (opcode 0x90, entry 000254): two's-complement negate of X1.
        /// </summary>
        [Test]
        public void Neg_W1_TwosComplement()
        {
            CpuND5000UC cpu = CreateRunner(out _);
            cpu.Regs.Wrf[0] = 5;
            cpu.Memory!.Write(Program, 1, 0x90);    // W1 NEG
            cpu.Memory.Write(Program + 1, 1, 0x03); // NOOP

            RunProgram(cpu, 50);

            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(unchecked((uint)-5)), "X1 := -5");
        }

        /// <summary>
        /// <c>F1 NEG</c> (opcode 0x94) of a raw-ZERO float yields <b>+0.0</b> (0x00000000, Z=1, S=0),
        /// NOT -0.0. The ND-5000 microcode NEG_F @003244 is a conditional ALU
        /// (<c>C,ALU ALU,FZRO ALUF,XOR ... COND,MZRO</c>): a zero operand is FORCED to +0.0 (FZRO);
        /// only a non-zero operand takes the XOR sign-flip. This pins the corrected all-three-cores-agree
        /// behavior (functional Neg.cs + nd500x Neg.c were fixed from a naive sign-flip that gave -0.0).
        /// A1 is the float register X-bank slot Wrf[4]. [NEG zero +0.0 2026-07-25]
        /// </summary>
        [Test]
        public void NegF_Zero_YieldsPositiveZero()
        {
            CpuND5000UC cpu = CreateRunner(out _);
            cpu.Regs.Wrf[4] = 0;                    // A1 = float 0.0
            cpu.Memory!.Write(Program, 1, 0x94);    // F1 NEG
            cpu.Memory.Write(Program + 1, 1, 0x03); // NOOP

            RunProgram(cpu, 50);

            Assert.Multiple(() =>
            {
                Assert.That(cpu.Regs.Wrf[4], Is.EqualTo(0u), "NEG of +0.0 -> +0.0 (FZRO), not -0.0 (0x80000000)");
                Assert.That(cpu.Regs.Zro, Is.EqualTo(1), "result is zero -> Z=1");
                Assert.That(cpu.Regs.Sgn, Is.EqualTo(0), "+0.0 is not negative -> S=0");
            });
        }

        /// <summary>
        /// <c>F1 NEG</c> of a NON-zero float flips the sign bit (the XOR path of NEG_F @003244).
        /// 0x40000000 (S=0) -> 0xC0000000 (S=1). Paired with <see cref="NegF_Zero_YieldsPositiveZero"/>
        /// this pins both arms of the conditional ALU. [NEG sign-flip 2026-07-25]
        /// </summary>
        [Test]
        public void NegF_NonZero_FlipsSignBit()
        {
            CpuND5000UC cpu = CreateRunner(out _);
            cpu.Regs.Wrf[4] = 0x40000000;           // A1 = a non-zero float (S=0)
            cpu.Memory!.Write(Program, 1, 0x94);    // F1 NEG
            cpu.Memory.Write(Program + 1, 1, 0x03); // NOOP

            RunProgram(cpu, 50);

            Assert.That(cpu.Regs.Wrf[4], Is.EqualTo(0xC0000000u), "NEG flips the sign bit of a non-zero float");
        }

        /// <summary>
        /// <c>W2 INV</c> (opcode 0x99, entry 000260): bitwise complement of X2.
        /// </summary>
        [Test]
        public void Inv_W2_Complement()
        {
            CpuND5000UC cpu = CreateRunner(out _);
            cpu.Regs.Wrf[1] = 0x0F0F0F0F;
            cpu.Memory!.Write(Program, 1, 0x99);    // W2 INV
            cpu.Memory.Write(Program + 1, 1, 0x03); // NOOP

            RunProgram(cpu, 50);

            Assert.That(cpu.Regs.Wrf[1], Is.EqualTo(0xF0F0F0F0u), "X2 := ~X2");
        }

        /// <summary>
        /// <c>W1 OR 0x33:S</c> (opcode 0xA0, entry 000344) - logic OR with a 6-bit SHORT constant.
        /// Per ND-500 Ref Manual Table 13 the :S constant is SIGN-extended for all data types, so
        /// 0x33 (bit 5 set) = -13 = 0xFFFFFFF3, and 0x0C | 0xFFFFFFF3 = 0xFFFFFFFF (all bits set).
        /// (Was 0x3F, which assumed the constant was unsigned - the microword's old bug.)
        /// </summary>
        [Test]
        public void Or_W1_Constant()
        {
            CpuND5000UC cpu = CreateRunner(out _);
            cpu.Regs.Wrf[0] = 0x0C;
            cpu.Memory!.Write(Program, 1, 0xA0);    // W1 OR
            cpu.Memory.Write(Program + 1, 1, 0x33); // constant :S = -13 (sign-extended)
            cpu.Memory.Write(Program + 2, 1, 0x03); // NOOP

            RunProgram(cpu, 50);

            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(0xFFFFFFFFu), "X1 := 0x0C | sign_ext(0x33=-13) = 0xFFFFFFFF");
        }

        /// <summary>
        /// <c>W1 XOR R2</c> (opcode 0xA4, entry 000347) - logic XOR with a register
        /// operand.
        /// </summary>
        [Test]
        public void Xor_W1_Register()
        {
            CpuND5000UC cpu = CreateRunner(out _);
            cpu.Regs.Wrf[0] = 0xFF00FF00;
            cpu.Regs.Wrf[1] = 0x0FF00FF0;
            cpu.Memory!.Write(Program, 1, 0xA4);    // W1 XOR
            cpu.Memory.Write(Program + 1, 1, 0xD1); // register R2
            cpu.Memory.Write(Program + 2, 1, 0x03); // NOOP

            RunProgram(cpu, 50);

            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(0xF0F0F0F0u), "X1 := X1 ^ X2");
        }

        /// <summary>
        /// <c>1 CLR</c> (opcode 0x84, entry 000307): clears integer register 1.
        /// </summary>
        [Test]
        public void Clr_W1_Zeroes()
        {
            CpuND5000UC cpu = CreateRunner(out _);
            cpu.Regs.Wrf[0] = 0xDEADBEEF;
            cpu.Memory!.Write(Program, 1, 0x84);    // 1 CLR
            cpu.Memory.Write(Program + 1, 1, 0x03); // NOOP

            RunProgram(cpu, 50);

            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(0u), "X1 := 0");
        }

        /// <summary>
        /// <c>W STZ B.4</c> (opcode 0x4A, entry 000316): stores zero to the memory
        /// operand.
        /// </summary>
        [Test]
        public void Stz_MemoryOperand()
        {
            CpuND5000UC cpu = CreateRunner(out ArrayMicroMemory mem);
            cpu.Regs.B = 0x6000;
            mem.Write(0x6000 + 16, 4, 0x12345678);
            cpu.Memory!.Write(Program, 1, 0x4A);        // W STZ
            cpu.Memory.Write(Program + 1, 1, 0x40 | 4); // local :S, d = 4
            cpu.Memory.Write(Program + 2, 1, 0x03);     // NOOP

            RunProgram(cpu, 50);

            Assert.That(mem.Read(0x6000 + 16, 4), Is.EqualTo(0u), "mem[B+16] := 0");
        }

        /// <summary>
        /// <c>W INCR B.4</c> (opcode 0x4F, entry 000333): increments the memory operand
        /// in place (read-modify-write through the OCA effective address).
        /// </summary>
        [Test]
        public void Incr_MemoryOperand()
        {
            CpuND5000UC cpu = CreateRunner(out ArrayMicroMemory mem);
            cpu.Regs.B = 0x6000;
            mem.Write(0x6000 + 16, 4, 41);
            cpu.Memory!.Write(Program, 1, 0x4F);        // W INCR
            cpu.Memory.Write(Program + 1, 1, 0x40 | 4); // local :S, d = 4
            cpu.Memory.Write(Program + 2, 1, 0x03);     // NOOP

            RunProgram(cpu, 60);

            Assert.That(mem.Read(0x6000 + 16, 4), Is.EqualTo(42u), "mem[B+16] += 1");
        }

        /// <summary>
        /// <c>W DECR R1</c> (opcode 0x51, entry 000335): decrements a register operand.
        /// </summary>
        [Test]
        public void Decr_RegisterOperand()
        {
            CpuND5000UC cpu = CreateRunner(out _);
            cpu.Regs.Wrf[0] = 10;
            cpu.Memory!.Write(Program, 1, 0x51);    // W DECR
            cpu.Memory.Write(Program + 1, 1, 0xD0); // register R1
            cpu.Memory.Write(Program + 2, 1, 0x03); // NOOP

            RunProgram(cpu, 60);

            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(9u), "R1 -= 1");
        }

        /// <summary>
        /// <c>W1 COMP</c> + <c>IF &lt; GO:B</c> / <c>IF &gt; GO:B</c> (opcodes 0x34, 0xCA,
        /// 0xC8): the compare sets the main status flags and the signed conditional
        /// branches steer on them - both taken and fall-through directions exercised.
        /// </summary>
        [Test]
        public void Comp_ThenSignedBranches()
        {
            // X1 = 3 compared against 7: X1 - 7 < 0, so IF < takes, IF > falls through.
            CpuND5000UC cpu = CreateRunner(out _);
            IMicroMemory m = cpu.Memory!;
            // 0x5000: W1 COMP 7:S      (34 07)
            // 0x5002: IF < GO:B +5     (CA 05) -> taken -> 0x5007
            // 0x5004: W2 := 0x63       (0D CD 63) poison - skipped
            // 0x5007: W1 COMP 2:S      (34 02)  X1 - 2 > 0
            // 0x5009: IF > GO:B +5     (C8 05) -> taken -> 0x500E
            // 0x500B: W3 := 0x63       (0E CD 63) poison - skipped
            // 0x500E: W2 := 9          (0D 09) both paths converge
            m.Write(0x5000, 1, 0x34); m.Write(0x5001, 1, 7);
            m.Write(0x5002, 1, 0xCA); m.Write(0x5003, 1, 5);
            m.Write(0x5004, 1, 0x0D); m.Write(0x5005, 1, 0xCD); m.Write(0x5006, 1, 0x63);
            m.Write(0x5007, 1, 0x34); m.Write(0x5008, 1, 2);
            m.Write(0x5009, 1, 0xC8); m.Write(0x500A, 1, 5);
            m.Write(0x500B, 1, 0x0E); m.Write(0x500C, 1, 0xCD); m.Write(0x500D, 1, 0x63);
            m.Write(0x500E, 1, 0x0D); m.Write(0x500F, 1, 9);
            m.Write(0x5010, 1, 0x03);

            cpu.Regs.Wrf[0] = 3;
            RunProgram(cpu, 200);

            Assert.That(cpu.Regs.Wrf[2], Is.EqualTo(0u), "IF > poison skipped");
            Assert.That(cpu.Regs.Wrf[1], Is.EqualTo(9u), "IF < took, IF > took, converged at := 9");
        }

        /// <summary>
        /// <c>W TEST B.4</c> (opcode 0x44, entry 000250) + <c>IF = GO:B</c>: TEST sets Z
        /// from the operand value; a zero operand takes the equal branch.
        /// </summary>
        [Test]
        public void Test_ZeroOperand_TakesEqualBranch()
        {
            CpuND5000UC cpu = CreateRunner(out ArrayMicroMemory mem);
            cpu.Regs.B = 0x6000;
            mem.Write(0x6000 + 16, 4, 0);
            IMicroMemory m = cpu.Memory!;
            // 0x5000: W TEST B.4       (44 44)
            // 0x5002: IF = GO:B +5     (C4 05) -> taken -> 0x5007
            // 0x5004: W1 := 0x63       (0C CD 63) poison - skipped
            // 0x5007: W1 := 4          (0C 04)
            m.Write(0x5000, 1, 0x44); m.Write(0x5001, 1, 0x40 | 4);
            m.Write(0x5002, 1, 0xC4); m.Write(0x5003, 1, 5);
            m.Write(0x5004, 1, 0x0C); m.Write(0x5005, 1, 0xCD); m.Write(0x5006, 1, 0x63);
            m.Write(0x5007, 1, 0x0C); m.Write(0x5008, 1, 4);
            m.Write(0x5009, 1, 0x03);

            RunProgram(cpu, 100);

            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(4u), "zero operand -> Z set -> branch taken");
        }

        /// <summary>
        /// <c>BI TEST b.0</c> (opcode 0x41): the BIT-typed TEST reads the operand byte and
        /// isolates ONE bit with the Bit Mask Generator's <c>A,PXBM</c> operand (A_OP 62,
        /// ND-05.020.01 §9.13 @8489). For a non-indexed operand PABABM = 0, so A,PXBM = 1 and
        /// the tested bit is bit 0 (the LSB) of the addressed byte - EXACTLY what the functional
        /// CpuND500 answer key does (BitPosition = 0 -> <c>(byte &gt;&gt; 0) &amp; 1</c>,
        /// InstructionHelpers.cs:531). Here bit 0 = 1, so the tested bit is non-zero and Z clears.
        /// This locks A,PXBM's bit-extraction independently of the sweep (and independently of the
        /// still-contested test-BI C-flag - CS 003243 microcode C=0 vs CpuND500 C=1). [A,PXBM]
        /// </summary>
        [Test]
        public void TestBi_Bit0Set_ClearsZero()
        {
            CpuND5000UC cpu = CreateRunner(out ArrayMicroMemory mem);
            cpu.Regs.B = 0x6000;
            mem.Write(0x6000, 1, 0x55); // 0101_0101 - bit 0 (LSB) = 1
            IMicroMemory m = cpu.Memory!;
            // 0x5000: BI TEST b.0   (41 C1 00)  operand = local:B, displacement 0 -> EA = B
            m.Write(0x5000, 1, 0x41); m.Write(0x5001, 1, 0xC1); m.Write(0x5002, 1, 0x00);
            m.Write(0x5003, 1, 0x03);

            cpu.StepOneMacroInstruction();   // prime: fetch the BI TEST
            cpu.StepOneMacroInstruction();   // retire the BI TEST

            Assert.That(cpu.Regs.Zro, Is.EqualTo(0), "bit 0 = 1 -> tested bit non-zero -> Z clear (A,PXBM = 1)");
        }

        /// <summary>
        /// <c>BI TEST b.0</c> (opcode 0x41) with bit 0 = 0: the isolated bit is zero, so Z sets.
        /// Confirms the A,PXBM mask selects the LSB (PABABM = 0 for non-indexed operands), i.e.
        /// the single-bit mask is 1, not some other bit. Paired with
        /// <see cref="TestBi_Bit0Set_ClearsZero"/> this pins the mask value both ways. [A,PXBM]
        /// </summary>
        [Test]
        public void TestBi_Bit0Clear_SetsZero()
        {
            CpuND5000UC cpu = CreateRunner(out ArrayMicroMemory mem);
            cpu.Regs.B = 0x6000;
            mem.Write(0x6000, 1, 0xFE); // 1111_1110 - bit 0 (LSB) = 0, all others 1
            IMicroMemory m = cpu.Memory!;
            // 0x5000: BI TEST b.0   (41 C1 00)  operand = local:B, displacement 0 -> EA = B
            m.Write(0x5000, 1, 0x41); m.Write(0x5001, 1, 0xC1); m.Write(0x5002, 1, 0x00);
            m.Write(0x5003, 1, 0x03);

            cpu.StepOneMacroInstruction();   // prime: fetch the BI TEST
            cpu.StepOneMacroInstruction();   // retire the BI TEST

            Assert.That(cpu.Regs.Zro, Is.EqualTo(1), "bit 0 = 0 -> tested bit zero -> Z set (A,PXBM selects the LSB only)");
        }

        /// <summary>
        /// <c>H GO</c> (opcode 0xC1, entry 000541): the HALFWORD-displacement GO variant -
        /// same JUMPEND microcode, two-byte displacement fetched per InstrDt.
        /// </summary>
        [Test]
        public void GoHalfword_SkipsPoison()
        {
            CpuND5000UC cpu = CreateRunner(out _);
            IMicroMemory m = cpu.Memory!;
            // 0x5000: W1 := 1          (0C 01)
            // 0x5002: H GO +8          (C1 00 08) -> target 0x5002 + 8 = 0x500A
            // 0x5005: W1 := 0x63       (0C CD 63) poison + NOOP pads
            // 0x500A: W1 + 2           (54 02) -> X1 = 3
            m.Write(0x5000, 1, 0x0C); m.Write(0x5001, 1, 1);
            m.Write(0x5002, 1, 0xC1); m.Write(0x5003, 1, 0); m.Write(0x5004, 1, 8);
            m.Write(0x5005, 1, 0x0C); m.Write(0x5006, 1, 0xCD); m.Write(0x5007, 1, 0x63);
            m.Write(0x5008, 1, 0x03); m.Write(0x5009, 1, 0x03);
            m.Write(0x500A, 1, 0x54); m.Write(0x500B, 1, 2);
            m.Write(0x500C, 1, 0x03);

            RunProgram(cpu, 80);

            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(3u), "H GO skipped the poison := 0x63");
        }

        /// <summary>
        /// <c>BY GO</c> (opcode 0xC0): the BYTE-displacement GO, backward this time - the
        /// displacement is signed.
        /// </summary>
        [Test]
        public void GoByte_BackwardDisplacement()
        {
            CpuND5000UC cpu = CreateRunner(out _);
            IMicroMemory m = cpu.Memory!;
            // 0x5000: W1 := 1          (0C 01)
            // 0x5002: H GO +9          (C1 00 09) -> 0x500B
            // 0x5005: W1 + 3           (54 03) <- backward target: X1 = 1 + 3 = 4
            // 0x5007: H GO +6          (C1 00 06) -> 0x500D (exit)
            // 0x500A: NOOP pad
            // 0x500B: BY GO -6         (C0 FA) -> 0x500B - 6 = 0x5005
            // 0x500D: NOOP terminator
            m.Write(0x5000, 1, 0x0C); m.Write(0x5001, 1, 1);
            m.Write(0x5002, 1, 0xC1); m.Write(0x5003, 1, 0); m.Write(0x5004, 1, 9);
            m.Write(0x5005, 1, 0x54); m.Write(0x5006, 1, 3);
            m.Write(0x5007, 1, 0xC1); m.Write(0x5008, 1, 0); m.Write(0x5009, 1, 6);
            m.Write(0x500A, 1, 0x03);
            m.Write(0x500B, 1, 0xC0); m.Write(0x500C, 1, 0xFA);
            m.Write(0x500D, 1, 0x03);

            RunProgram(cpu, 120);

            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(4u), "BY GO -6 reached the + 3");
        }

        /// <summary>
        /// <c>W1 =: B.4</c> (opcode 0x20, entry 000220): the reverse store - register
        /// value written to the memory operand.
        /// </summary>
        [Test]
        public void ReverseStore_W1_ToMemory()
        {
            CpuND5000UC cpu = CreateRunner(out ArrayMicroMemory mem);
            cpu.Regs.Wrf[0] = 0xABCD1234;
            cpu.Regs.B = 0x6000;
            cpu.Memory!.Write(Program, 1, 0x20);        // W1 =:
            cpu.Memory.Write(Program + 1, 1, 0x40 | 4); // local :S, d = 4
            cpu.Memory.Write(Program + 2, 1, 0x03);     // NOOP

            RunProgram(cpu, 60);

            Assert.That(mem.Read(0x6000 + 16, 4), Is.EqualTo(0xABCD1234u), "mem[B+16] := X1");
        }

        /// <summary>
        /// <c>W1 =: R2</c> - reverse store to a register operand (pure OR-port path, no
        /// memory access).
        /// </summary>
        [Test]
        public void ReverseStore_W1_ToRegister()
        {
            CpuND5000UC cpu = CreateRunner(out _);
            cpu.Regs.Wrf[0] = 77;
            cpu.Memory!.Write(Program, 1, 0x20);    // W1 =:
            cpu.Memory.Write(Program + 1, 1, 0xD1); // register R2
            cpu.Memory.Write(Program + 2, 1, 0x03); // NOOP

            RunProgram(cpu, 60);

            Assert.That(cpu.Regs.Wrf[1], Is.EqualTo(77u), "X2 := X1 via reverse store");
        }

        /// <summary>
        /// <c>W MOVE B.4, B.8</c> (opcode 0x1A, entry 000231): the two-operand
        /// memory-to-memory move (source operand 1, destination operand 2).
        /// </summary>
        [Test]
        public void Move_MemoryToMemory()
        {
            CpuND5000UC cpu = CreateRunner(out ArrayMicroMemory mem);
            cpu.Regs.B = 0x6000;
            mem.Write(0x6000 + 16, 4, 0x5EAF00D5);
            mem.Write(0x6000 + 32, 4, 0);
            cpu.Memory!.Write(Program, 1, 0x1A);        // W MOVE
            cpu.Memory.Write(Program + 1, 1, 0x40 | 4); // operand 1: local :S d=4 (src)
            cpu.Memory.Write(Program + 2, 1, 0x40 | 8); // operand 2: local :S d=8 (dest)
            cpu.Memory.Write(Program + 3, 1, 0x03);     // NOOP

            RunProgram(cpu, 80);

            Assert.That(mem.Read(0x6000 + 32, 4), Is.EqualTo(0x5EAF00D5u), "mem[B+32] := mem[B+16]");
        }

        /// <summary>
        /// <c>W1 AND 0x0F:S</c> (opcode 0xE4, entry 000341) - logic AND with a constant
        /// operand.
        /// </summary>
        [Test]
        public void And_W1_Constant()
        {
            CpuND5000UC cpu = CreateRunner(out _);
            cpu.Regs.Wrf[0] = 0x3C;
            cpu.Memory!.Write(Program, 1, 0xE4);    // W1 AND
            cpu.Memory.Write(Program + 1, 1, 0x0F); // constant :S
            cpu.Memory.Write(Program + 2, 1, 0x03); // NOOP

            RunProgram(cpu, 50);

            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(0x0Cu), "X1 := 0x3C & 0x0F");
        }

        /// <summary>
        /// <c>W1 - 3:S</c> (opcode 0x60, entry 000270 SUB): register minus operand.
        /// Word sub = Subtract variant 2 (dataTypes[BY,H,W,F,D][2] = W) = 0x60-63; 0x68 is D1 -
        /// (double). Verified from the functional decoder DetermineDataType.
        /// </summary>
        [Test]
        public void Sub_W1_Constant()
        {
            CpuND5000UC cpu = CreateRunner(out _);
            cpu.Regs.Wrf[0] = 10;
            cpu.Memory!.Write(Program, 1, 0x60);    // W1 -
            cpu.Memory.Write(Program + 1, 1, 3);    // constant :S
            cpu.Memory.Write(Program + 2, 1, 0x03); // NOOP

            RunProgram(cpu, 50);

            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(7u), "X1 := 10 - 3 via real SUB");
        }

        /// <summary>
        /// <c>W SUB2 R1, 7:S</c> (opcode 0xE0, entry 000274): two-operand subtract with
        /// the ORD,OP1 write-back to operand 1.
        /// </summary>
        [Test]
        public void Sub2_RegisterDest_ConstantSource()
        {
            CpuND5000UC cpu = CreateRunner(out _);
            cpu.Regs.Wrf[0] = 30;
            cpu.Memory!.Write(Program, 1, 0xE0);    // W SUB2
            cpu.Memory.Write(Program + 1, 1, 0xD0); // operand 1: register R1 (dest)
            cpu.Memory.Write(Program + 2, 1, 7);    // operand 2: constant :S (src)
            cpu.Memory.Write(Program + 3, 1, 0x03); // NOOP

            RunProgram(cpu, 60);

            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(23u), "R1 := R1 - 7 via real SUB2");
        }

        /// <summary>
        /// <c>W1 * 6:S</c> (opcode 0x6C, entry 002305 MULW): integer multiply through the
        /// AAP accelerator path (AAP2,IMUL + AAPSYNC). Word mul = Multiply variant 2 = 0x6C-6F;
        /// 0x74 is D1 * (double). Verified from the functional decoder DetermineDataType.
        /// </summary>
        [Test]
        public void Mul_W1_Constant()
        {
            CpuND5000UC cpu = CreateRunner(out _);
            cpu.Regs.Wrf[0] = 7;
            cpu.Memory!.Write(Program, 1, 0x6C);    // W1 *
            cpu.Memory.Write(Program + 1, 1, 6);    // constant :S
            cpu.Memory.Write(Program + 2, 1, 0x03); // NOOP

            RunProgram(cpu, 200);

            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(42u), "X1 := 7 * 6 via real MULW");
        }

        /// <summary>
        /// <c>W1 / n:S</c> (opcode 0x78 = integer word divide DIVW, entry 002430; NOTE 0xE8 is the
        /// DOUBLE divide DIVD - an earlier version of this test used 0xE8 and so ran the wrong
        /// routine): the real DIV_INT non-restoring
        /// divide runs to completion and the quotient (in X1) matches integer division. Covers
        /// the split condition COND,AQSLZ (Q0-for-ALU / LCZ-for-sequencer), the M31 dividend
        /// latch, and the shift-then-subtract divide-step recurrence. Divisor is a single-byte
        /// positive constant (the test operand encoding); the signed-dividend case exercises the
        /// INTSGNT sign correction.
        /// </summary>
        [TestCase(42u, (byte)5, 8)]
        [TestCase(100u, (byte)5, 20)]
        [TestCase(10u, (byte)2, 5)]
        [TestCase(7u, (byte)1, 7)]
        [TestCase(9u, (byte)4, 2)]
        [TestCase(2u, (byte)5, 0)]
        [TestCase(1000u, (byte)7, 142)]
        [TestCase(255u, (byte)16, 15)]
        [TestCase(63u, (byte)8, 7)]
        [TestCase(unchecked((uint)-42), (byte)5, -8)]
        [TestCase(unchecked((uint)-100), (byte)7, -14)]
        public void Div_W1_MatchesIntegerDivision(uint dividend, byte divisor, int expectedQuotient)
        {
            CpuND5000UC cpu = CreateRunner(out _);
            cpu.Regs.Wrf[0] = dividend;
            cpu.Memory!.Write(Program, 1, 0x78);        // W1 / (integer word divide DIVW = 0x78; 0xE8 is DOUBLE DIVD)
            cpu.Memory.Write(Program + 1, 1, divisor);  // constant :S (CONSTANT_SHORT, divisor < 32)
            cpu.Memory.Write(Program + 2, 1, 0x03);     // NOOP

            RunProgram(cpu, 400);

            Assert.That((int)cpu.Regs.Wrf[0], Is.EqualTo(expectedQuotient),
                $"{(int)dividend} / {divisor} = {expectedQuotient}");
        }

        /// <summary>
        /// <c>SCPUNO</c> (opcode 0xFFFC, '87 extension, ND-500 Ref Manual 16.36) - "store CPU number".
        /// In single-CPU emulation the CPU number is 0, so the instruction stores 0 to the destination
        /// and sets the data-status per the stored value (ST,SAVA / rule 4040): <b>Z=1</b> (value 0),
        /// S=0 (not negative), C=0, O=0. This locks the fix that regenerated the STALE golden (which had
        /// stored 0x0A with Z=0 from a pre-0-CPU-number functional) - the microword already stored 0
        /// with Z=1, matching the current functional CpuND500 Scpuno.cs and nd500x. Manual-derived
        /// hard-assert per the per-instruction validation rule. [SCPUNO 2026-07-25]
        /// </summary>
        [Test]
        public void Scpuno_SingleCpu_StoresZeroSetsZ()
        {
            CpuND5000UC cpu = CreateRunner(out ArrayMicroMemory mem);
            cpu.Regs.B = 0x2000;
            // Exact bytes from the STRING_scpuno golden vector 1: FF FC C4 00 00 00 00, dest = B+0.
            IMicroMemory m = cpu.Memory!;
            m.Write(Program + 0, 1, 0xFF); m.Write(Program + 1, 1, 0xFC);   // SCPUNO opcode
            m.Write(Program + 2, 1, 0xC4);                                   // destination operand specifier
            m.Write(Program + 3, 1, 0x00); m.Write(Program + 4, 1, 0x00);
            m.Write(Program + 5, 1, 0x00); m.Write(Program + 6, 1, 0x00);
            m.Write(Program + 7, 1, 0x03);                                   // trailing NOOP retires the fetch

            cpu.StepOneMacroInstruction();   // prime: fetch SCPUNO
            cpu.StepOneMacroInstruction();   // retire SCPUNO

            Assert.Multiple(() =>
            {
                Assert.That(mem.Read(0x2000, 4), Is.EqualTo(0u), "single-CPU number is 0 -> stored 0 at the destination");
                Assert.That(cpu.Regs.Zro, Is.EqualTo(1), "stored value 0 -> Z=1 (ST,SAVA)");
                Assert.That(cpu.Regs.Sgn, Is.EqualTo(0), "0 is not negative -> S=0");
                Assert.That(cpu.Regs.Cry, Is.EqualTo(0), "SCPUNO clears C (rule 4040)");
                Assert.That(cpu.Regs.Ovfl, Is.EqualTo(0), "SCPUNO clears O (rule 4040)");
            });
        }
    }
}
