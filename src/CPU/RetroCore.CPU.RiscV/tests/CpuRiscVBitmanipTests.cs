//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   RISC-V ISA Manual release 20260120, Vol I chapter 29 "B Extension for Bit Manipulation",
//   section 29.1.9 (the encoding and operation of each instruction).
//

using System.Runtime.CompilerServices;
using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// Zba, Zbb and Zbs: results at the edges the spec's operation text defines (zero inputs, bit 31
/// on RV32, the word forms on RV64), the gating flags, and the decode of the shift-immediate
/// slots these extensions share with SLLI, SRLI and SRAI.
/// </summary>
/// <remarks>
/// Expected values are worked out by hand from the operation text, not by calling the code.
/// The official uzba, uzbb and uzbs suites in <see cref="RiscVOfficialTests"/> cover the same
/// instructions with assembler-built programs.
/// </remarks>
[TestFixture]
public class CpuRiscVBitmanipTests : CpuRiscVTestFixture
{
    private const uint OP = 0x33, OP_32 = 0x3B, OP_IMM = 0x13, OP_IMM_32 = 0x1B;
    private const ulong ILLEGAL_INSTRUCTION = 2;
    private const IsaExtensions Zb = IsaExtensions.Zba | IsaExtensions.Zbb | IsaExtensions.Zbs;

    // ── Zba ────────────────────────────────────────────────────

    [TestCase(Xlen.Rv32, 2u, 1, 0x1000ul, 0x2000ul, 0x4000ul)]           // sh1add: (0x1000 << 1) + 0x2000
    [TestCase(Xlen.Rv32, 4u, 2, 0x1000ul, 0x2000ul, 0x6000ul)]           // sh2add
    [TestCase(Xlen.Rv32, 6u, 3, 0x1000ul, 0x2000ul, 0xA000ul)]           // sh3add
    [TestCase(Xlen.Rv32, 2u, 1, 0x40000000ul, 0ul, 0xFFFFFFFF80000000ul)] // RV32 wraps at 32 bits, sign-extended
    [TestCase(Xlen.Rv64, 2u, 1, 0x40000000ul, 0ul, 0x80000000ul)]        // RV64 does not
    public void ShAdd(Xlen xlen, uint funct3, int n, ulong rs1, ulong rs2, ulong expected)
    {
        Assert.That(Run(xlen, EncR(OP, 10, funct3, 11, 12, 0x10), rs1, rs2), Is.EqualTo(expected), $"sh{n}add");
    }

    [TestCase(0u, 0x0800003Bu)]          // add.uw: zext32(rs1) + rs2
    [TestCase(1u, 0x2000203Bu)]          // sh1add.uw
    [TestCase(2u, 0x2000403Bu)]          // sh2add.uw
    [TestCase(3u, 0x2000603Bu)]          // sh3add.uw
    public void ShAddUw_ZeroExtendsTheLowWord(uint n, uint match)
    {
        // rs1 = 0xFFFFFFFF_80000001: only the low word 0x80000001 is used, zero-extended.
        ulong result = Run(Xlen.Rv64, match | (10u << 7) | (11u << 15) | (12u << 20), 0xFFFFFFFF80000001ul, 0x10ul);
        Assert.That(result, Is.EqualTo((0x80000001ul << (int)n) + 0x10ul));
    }

    [Test]
    public void SlliUw_ShiftsTheZeroExtendedWord()
    {
        // slli.uw a0, a1, 33: 0x80000001 << 33
        uint ir = EncI(OP_IMM_32, 10, 1, 11, (0x02 << 6) | 33);
        Assert.That(Run(Xlen.Rv64, ir, 0xFFFFFFFF80000001ul, 0), Is.EqualTo(0x0000000200000000ul));
    }

    // ── Zbb ────────────────────────────────────────────────────

    [TestCase(Xlen.Rv32, 0x00000000ul, 32ul)]
    [TestCase(Xlen.Rv32, 0x00000001ul, 31ul)]
    [TestCase(Xlen.Rv32, 0xFFFFFFFF80000000ul, 0ul)]
    [TestCase(Xlen.Rv64, 0x00000000ul, 64ul)]
    [TestCase(Xlen.Rv64, 0x00000001ul, 63ul)]
    [TestCase(Xlen.Rv64, 0x0000000080000000ul, 32ul)]
    public void Clz(Xlen xlen, ulong rs1, ulong expected)
    {
        Assert.That(Run(xlen, Unary(OP_IMM, 0), rs1, 0), Is.EqualTo(expected));
    }

    [TestCase(Xlen.Rv32, 0x00000000ul, 32ul)]
    [TestCase(Xlen.Rv32, 0xFFFFFFFF80000000ul, 31ul)]
    [TestCase(Xlen.Rv64, 0x00000000ul, 64ul)]
    [TestCase(Xlen.Rv64, 0x8000000000000000ul, 63ul)]
    public void Ctz(Xlen xlen, ulong rs1, ulong expected)
    {
        Assert.That(Run(xlen, Unary(OP_IMM, 1), rs1, 0), Is.EqualTo(expected));
    }

    [TestCase(Xlen.Rv32, 0xFFFFFFFFFFFFFFFFul, 32ul)]
    [TestCase(Xlen.Rv64, 0xFFFFFFFFFFFFFFFFul, 64ul)]
    [TestCase(Xlen.Rv64, 0x00000000F0F0F0F0ul, 16ul)]
    public void Cpop(Xlen xlen, ulong rs1, ulong expected)
    {
        Assert.That(Run(xlen, Unary(OP_IMM, 2), rs1, 0), Is.EqualTo(expected));
    }

    [TestCase(0, 0xFFFFFFFF00000000ul, 32ul)]   // clzw of 0: 32, upper word ignored
    [TestCase(1, 0x0000000100000000ul, 32ul)]   // ctzw of 0
    [TestCase(2, 0xFFFFFFFF00000003ul, 2ul)]    // cpopw
    public void WordCounts_LookAtTheLowWordOnly(int which, ulong rs1, ulong expected)
    {
        Assert.That(Run(Xlen.Rv64, Unary(OP_IMM_32, which), rs1, 0), Is.EqualTo(expected));
    }

    [Test]
    public void MinMax_SignedAndUnsigned()
    {
        ulong minus1 = 0xFFFFFFFFFFFFFFFFul;
        Assert.That(Run(Xlen.Rv32, EncR(OP, 10, 6, 11, 12, 0x05), minus1, 1), Is.EqualTo(1ul), "max");
        Assert.That(Run(Xlen.Rv32, EncR(OP, 10, 7, 11, 12, 0x05), minus1, 1), Is.EqualTo(minus1), "maxu");
        Assert.That(Run(Xlen.Rv32, EncR(OP, 10, 4, 11, 12, 0x05), minus1, 1), Is.EqualTo(minus1), "min");
        Assert.That(Run(Xlen.Rv32, EncR(OP, 10, 5, 11, 12, 0x05), minus1, 1), Is.EqualTo(1ul), "minu");
    }

    [Test]
    public void AndnOrnXnor()
    {
        Assert.That(Run(Xlen.Rv64, EncR(OP, 10, 7, 11, 12, 0x20), 0xFFul, 0x0Ful), Is.EqualTo(0xF0ul), "andn");
        Assert.That(Run(Xlen.Rv64, EncR(OP, 10, 6, 11, 12, 0x20), 0x00ul, 0xFFFFFFFFFFFFFF0Ful), Is.EqualTo(0xF0ul), "orn");
        Assert.That(Run(Xlen.Rv64, EncR(OP, 10, 4, 11, 12, 0x20), 0xF0ul, 0x0Ful), Is.EqualTo(0xFFFFFFFFFFFFFF00ul), "xnor");
    }

    [Test]
    public void SextZext()
    {
        Assert.That(Run(Xlen.Rv64, Unary(OP_IMM, 4), 0x80ul, 0), Is.EqualTo(0xFFFFFFFFFFFFFF80ul), "sext.b");
        Assert.That(Run(Xlen.Rv64, Unary(OP_IMM, 5), 0x8000ul, 0), Is.EqualTo(0xFFFFFFFFFFFF8000ul), "sext.h");
        Assert.That(Run(Xlen.Rv32, EncR(OP, 10, 4, 11, 0, 0x04), 0xFFFFFFFFFFFF8001ul, 0), Is.EqualTo(0x8001ul), "zext.h RV32");
        Assert.That(Run(Xlen.Rv64, EncR(OP_32, 10, 4, 11, 0, 0x04), 0xFFFFFFFFFFFF8001ul, 0), Is.EqualTo(0x8001ul), "zext.h RV64");
    }

    [TestCase(Xlen.Rv32, 1ul, 0xFFFFFFFF80000000ul)]                  // ror by 1: bit 0 to bit 31, sign-extended
    [TestCase(Xlen.Rv64, 1ul, 0x8000000000000000ul)]
    public void Ror_ByOne(Xlen xlen, ulong rs1, ulong expected)
    {
        Assert.That(Run(xlen, EncR(OP, 10, 5, 11, 12, 0x30), rs1, 1), Is.EqualTo(expected));
    }

    [TestCase(Xlen.Rv32, 33ul, 0x00000002ul)]   // rol uses the low 5 bits of rs2: 33 -> 1
    [TestCase(Xlen.Rv64, 65ul, 0x00000002ul)]   // and 6 on RV64: 65 -> 1
    [TestCase(Xlen.Rv32, 32ul, 0x00000001ul)]   // 32 -> 0: unchanged
    public void Rol_MasksTheAmount(Xlen xlen, ulong amount, ulong expected)
    {
        Assert.That(Run(xlen, EncR(OP, 10, 1, 11, 12, 0x30), 1ul, amount), Is.EqualTo(expected));
    }

    [Test]
    public void Rori_Rv64_SixBitAmount()
    {
        // rori a0, a1, 32 swaps the words.
        uint ir = EncI(OP_IMM, 10, 5, 11, (0x18 << 6) | 32);
        Assert.That(Run(Xlen.Rv64, ir, 0x0000000100000002ul, 0), Is.EqualTo(0x0000000200000001ul));
    }

    [Test]
    public void WordRotates_SignExtendTheResult()
    {
        Assert.That(Run(Xlen.Rv64, EncR(OP_32, 10, 5, 11, 12, 0x30), 0xFFFFFFFF00000001ul, 1), Is.EqualTo(0xFFFFFFFF80000000ul), "rorw");
        Assert.That(Run(Xlen.Rv64, EncR(OP_32, 10, 1, 11, 12, 0x30), 0x0000000040000000ul, 1), Is.EqualTo(0xFFFFFFFF80000000ul), "rolw");
        Assert.That(Run(Xlen.Rv64, EncI(OP_IMM_32, 10, 5, 11, (0x30 << 5) | 1), 0x0000000000000001ul, 0), Is.EqualTo(0xFFFFFFFF80000000ul), "roriw");
    }

    [Test]
    public void OrcB()
    {
        uint ir = EncI(OP_IMM, 10, 5, 11, 0x287);
        Assert.That(Run(Xlen.Rv32, ir, 0x00100800ul, 0), Is.EqualTo(0x00FFFF00ul));
        Assert.That(Run(Xlen.Rv32, ir, 0x80000000ul, 0), Is.EqualTo(0xFFFFFFFFFF000000ul));
        Assert.That(Run(Xlen.Rv64, ir, 0x0100000000000001ul, 0), Is.EqualTo(0xFF000000000000FFul));
    }

    [Test]
    public void Rev8()
    {
        Assert.That(Run(Xlen.Rv32, EncI(OP_IMM, 10, 5, 11, 0x698), 0x000000F1ul, 0), Is.EqualTo(0xFFFFFFFFF1000000ul));
        Assert.That(Run(Xlen.Rv64, EncI(OP_IMM, 10, 5, 11, 0x6B8), 0x0102030405060708ul, 0), Is.EqualTo(0x0807060504030201ul));
    }

    // ── Zbs ────────────────────────────────────────────────────

    [Test]
    public void SingleBit_Rv32_Bit31()
    {
        // Setting, clearing and inverting bit 31 on RV32 moves the sign extension with it.
        Assert.That(Run(Xlen.Rv32, EncR(OP, 10, 1, 11, 12, 0x14), 0ul, 31), Is.EqualTo(0xFFFFFFFF80000000ul), "bset");
        Assert.That(Run(Xlen.Rv32, EncR(OP, 10, 1, 11, 12, 0x24), 0xFFFFFFFFFFFFFFFFul, 31), Is.EqualTo(0x7FFFFFFFul), "bclr");
        Assert.That(Run(Xlen.Rv32, EncR(OP, 10, 1, 11, 12, 0x34), 0ul, 63), Is.EqualTo(0xFFFFFFFF80000000ul), "binv, index 63 masks to 31");
        Assert.That(Run(Xlen.Rv32, EncR(OP, 10, 5, 11, 12, 0x24), 0xFFFFFFFF80000000ul, 31), Is.EqualTo(1ul), "bext");
    }

    [Test]
    public void SingleBit_Rv64_Immediates()
    {
        Assert.That(Run(Xlen.Rv64, EncI(OP_IMM, 10, 1, 11, (0x0A << 6) | 40), 0ul, 0), Is.EqualTo(1ul << 40), "bseti");
        Assert.That(Run(Xlen.Rv64, EncI(OP_IMM, 10, 1, 11, (0x12 << 6) | 63), 0xFFFFFFFFFFFFFFFFul, 0), Is.EqualTo(0x7FFFFFFFFFFFFFFFul), "bclri");
        Assert.That(Run(Xlen.Rv64, EncI(OP_IMM, 10, 1, 11, (0x1A << 6) | 0), 1ul, 0), Is.EqualTo(0ul), "binvi");
        Assert.That(Run(Xlen.Rv64, EncI(OP_IMM, 10, 5, 11, (0x12 << 6) | 33), 1ul << 33, 0), Is.EqualTo(1ul), "bexti");
    }

    // ── Gating and decode ──────────────────────────────────────

    [TestCase(IsaExtensions.Zba, 0x20002033u)]            // sh1add
    [TestCase(IsaExtensions.Zbb, 0x60001013u)]            // clz
    [TestCase(IsaExtensions.Zbs, 0x28001033u)]            // bset
    public void WithoutItsFlag_IsIllegal(IsaExtensions flag, uint match)
    {
        IsaExtensions others = IsaExtensions.M | (Zb & ~flag);
        CpuRiscV cpu = Build(Xlen.Rv32, others);
        Step(cpu, match | (10u << 7) | (11u << 15));
        Assert.That(cpu.Registers.State.Csrs.Mcause, Is.EqualTo(ILLEGAL_INSTRUCTION));
    }

    [TestCase(Xlen.Rv32)]
    [TestCase(Xlen.Rv64)]
    public void ShiftImmediateSlots_StillDecodeEveryShamt(Xlen xlen)
    {
        // The Zbb counting ops share OP-IMM funct3 001 with SLLI and differ in bits 24:20, so
        // that slot's index now covers bits 31:20. Every legal shift amount must still be a shift.
        RiscVInstructionset table = RiscVInstructionset.For(xlen, IsaExtensions.M | Zb);
        int shamts = xlen == Xlen.Rv64 ? 64 : 32;
        for (int shamt = 0; shamt < shamts; shamt++)
        {
            uint imm = (uint)shamt << 20;
            Assert.That(table.Decode(0x00001013u | imm)?.Mnemonic, Is.EqualTo("slli"), $"slli {shamt}");
            Assert.That(table.Decode(0x00005013u | imm)?.Mnemonic, Is.EqualTo("srli"), $"srli {shamt}");
            Assert.That(table.Decode(0x40005013u | imm)?.Mnemonic, Is.EqualTo("srai"), $"srai {shamt}");
        }
    }

    [Test]
    public void CountingSlot_UnusedRs2Values_AreIllegal()
    {
        RiscVInstructionset table = RiscVInstructionset.For(Xlen.Rv32, IsaExtensions.M | Zb);
        Assert.That(table.Decode(0x60301013u), Is.Null, "0110000 00011: no instruction");
        Assert.That(table.Decode(0x60601013u), Is.Null, "0110000 00110: no instruction");
        Assert.That(table.Decode(0x60501013u)?.Mnemonic, Is.EqualTo("sext.h"));
    }

    [Test]
    public void Disassembler_PrintsUnaryForm()
    {
        CpuRiscV cpu = Build(Xlen.Rv32, IsaExtensions.M | Zb);
        Assert.That(cpu.Disassembler.DisassembleSingleInstruction(0, Unary(OP_IMM, 0)), Is.EqualTo("clz a0, a1"));
    }

    // ── Helpers ────────────────────────────────────────────────

    // clz/ctz/cpop/sext.b/sext.h (OP-IMM) or clzw/ctzw/cpopw (OP-IMM-32): 0110000 which rs1=a1 001 rd=a0
    private static uint Unary(uint opcode, int which) => EncI(opcode, 10, 1, 11, 0x600 | which);

    private static CpuRiscV Build(Xlen xlen, IsaExtensions extensions)
    {
        CpuRiscV cpu = new CpuRiscV(new TestBus(64 * 1024), xlen, extensions);
        cpu.Reset();
        cpu.Registers.State.Csrs.Write(CSRFile.MTVEC, 0x1000);
        return cpu;
    }

    private static void Step(CpuRiscV cpu, uint instruction)
    {
        cpu.Bus.WriteMemory32(0, instruction);
        cpu.Registers.State.PC = 0;
        cpu.ExecuteOne();
    }

    // Runs one instruction with a1 = rs1 and a2 = rs2 (stored as the hart keeps them: RV32 values
    // sign-extended), and returns a0. Fails if the instruction trapped.
    private static ulong Run(Xlen xlen, uint instruction, ulong rs1, ulong rs2)
    {
        CpuRiscV cpu = Build(xlen, IsaExtensions.M | Zb);
        ref CpuStateRiscV s = ref cpu.Registers.State;
        Unsafe.Add(ref s.X0, 11) = xlen == Xlen.Rv32 ? (ulong)(long)(int)rs1 : rs1;
        Unsafe.Add(ref s.X0, 12) = xlen == Xlen.Rv32 ? (ulong)(long)(int)rs2 : rs2;
        Step(cpu, instruction);
        Assert.That(s.PC, Is.EqualTo(4ul), $"0x{instruction:X8} trapped, mcause {s.Csrs.Mcause}");
        return s.X10;
    }
}
