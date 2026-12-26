//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   RISC-V ISA Manual release 20260120, Vol I chapter 27 "C Extension for Compressed Instructions",
//   section 27.1.8 "RVC Instruction Set Listings".
//

using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// The C extension: what each 16-bit code expands to, which codes are reserved, and how a
/// 16-bit instruction changes PC, links, traps and disassembles.
/// </summary>
/// <remarks>
/// The 16-bit codes below were worked out by hand from the bit layouts in the spec's RVC
/// listing, field by field, and the expected 32-bit words come from this fixture's own
/// encoders, not from the expanders under test. The official rv32uc and rv64uc suites in
/// <see cref="RiscVOfficialTests"/> cover the same ground with assembler-built code.
/// </remarks>
[TestFixture]
public class CpuRiscVCompressedTests : CpuRiscVTestFixture
{
    private const uint OP_IMM = 0x13, OP_IMM_32 = 0x1B, OP = 0x33, OP_32 = 0x3B, LOAD = 0x03, STORE = 0x23;
    private const uint LUI = 0x37, BRANCH = 0x63, JALR = 0x67, JAL = 0x6F;
    private const ulong ILLEGAL_INSTRUCTION = 2, INSTRUCTION_ACCESS_FAULT = 1, MISALIGNED_FETCH = 0;
    private const ulong TrapVector = 0x1000;

    // ── Expansion, both widths ─────────────────────────────────

    [TestCase(0x0001u, "c.nop -> addi x0, x0, 0")]
    [TestCase(0x4505u, "c.li a0, 1")]
    [TestCase(0x1141u, "c.addi sp, -16")]
    [TestCase(0x0800u, "c.addi4spn s0, sp, 16")]
    [TestCase(0x7139u, "c.addi16sp sp, -64")]
    [TestCase(0x6505u, "c.lui a0, 1")]
    [TestCase(0x852Eu, "c.mv a0, a1")]
    [TestCase(0x952Eu, "c.add a0, a1")]
    [TestCase(0x8D0Du, "c.sub a0, a1")]
    [TestCase(0x8D2Du, "c.xor a0, a1")]
    [TestCase(0x8D4Du, "c.or a0, a1")]
    [TestCase(0x8D6Du, "c.and a0, a1")]
    [TestCase(0x8105u, "c.srli a0, 1")]
    [TestCase(0x8505u, "c.srai a0, 1")]
    [TestCase(0x8905u, "c.andi a0, 1")]
    [TestCase(0x0506u, "c.slli a0, 1")]
    [TestCase(0x415Cu, "c.lw a5, 4(a0)")]
    [TestCase(0x413Cu, "c.lw a5, 64(a0)")]
    [TestCase(0xC15Cu, "c.sw a5, 4(a0)")]
    [TestCase(0x40B2u, "c.lwsp ra, 12(sp)")]
    [TestCase(0xC606u, "c.swsp ra, 12(sp)")]
    [TestCase(0xC501u, "c.beqz a0, +8")]
    [TestCase(0xE501u, "c.bnez a0, +8")]
    [TestCase(0xA011u, "c.j +4")]
    [TestCase(0xBFFDu, "c.j -2")]
    [TestCase(0x8082u, "c.jr ra")]
    [TestCase(0x9502u, "c.jalr a0")]
    [TestCase(0x9002u, "c.ebreak")]
    public void Expand_BothWidths(uint code, string what)
    {
        uint expected = Expected(code);
        Assert.That(Expand(Xlen.Rv32, code), Is.EqualTo(expected), what + " on RV32");
        Assert.That(Expand(Xlen.Rv64, code), Is.EqualTo(expected), what + " on RV64");
    }

    // The code points where the two widths differ.
    [TestCase(0x2505u, "c.jal +1568 (RV32) / c.addiw a0, 1 (RV64)")]
    [TestCase(0x650Cu, "c.flw (RV32, illegal without F) / c.ld a1, 8(a0) (RV64)")]
    [TestCase(0xE50Cu, "c.fsw (RV32, illegal without F) / c.sd a1, 8(a0) (RV64)")]
    [TestCase(0x60A2u, "c.flwsp (RV32) / c.ldsp ra, 8(sp) (RV64)")]
    [TestCase(0xE406u, "c.fswsp (RV32) / c.sdsp ra, 8(sp) (RV64)")]
    [TestCase(0x9D0Du, "reserved (RV32) / c.subw a0, a1 (RV64)")]
    [TestCase(0x9D2Du, "reserved (RV32) / c.addw a0, a1 (RV64)")]
    [TestCase(0x9101u, "custom shamt[5] (RV32) / c.srli a0, 32 (RV64)")]
    [TestCase(0x9505u, "custom shamt[5] (RV32) / c.srai a0, 33 (RV64)")]
    [TestCase(0x1506u, "custom shamt[5] (RV32) / c.slli a0, 33 (RV64)")]
    public void Expand_ByWidth(uint code, string what)
    {
        Assert.That(Expand(Xlen.Rv32, code), Is.EqualTo(ExpectedRv32(code)), what + " on RV32");
        Assert.That(Expand(Xlen.Rv64, code), Is.EqualTo(ExpectedRv64(code)), what + " on RV64");
    }

    [TestCase(0x0000u, "all zeros: the defined illegal instruction")]
    [TestCase(0x0004u, "c.addi4spn with nzuimm = 0")]
    [TestCase(0x6101u, "c.addi16sp with nzimm = 0")]
    [TestCase(0x6501u, "c.lui with nzimm = 0")]
    [TestCase(0x4002u, "c.lwsp with rd = 0")]
    [TestCase(0x8002u, "c.jr with rs1 = 0")]
    [TestCase(0x8000u, "quadrant 0, funct3 100")]
    [TestCase(0x9C41u, "quadrant 1, 100 1 11 funct2 10")]
    [TestCase(0x9C61u, "quadrant 1, 100 1 11 funct2 11")]
    [TestCase(0x250Cu, "c.fld without D")]
    [TestCase(0x2082u, "c.fldsp without D")]
    public void Reserved_IsIllegal_BothWidths(uint code, string what)
    {
        Assert.That(Expand(Xlen.Rv32, code), Is.EqualTo(0u), what + " on RV32");
        Assert.That(Expand(Xlen.Rv64, code), Is.EqualTo(0u), what + " on RV64");
    }

    [Test]
    public void AddiwWithRdZero_IsReservedOnRv64()
    {
        Assert.That(Expand(Xlen.Rv64, 0x2001u), Is.EqualTo(0u));
    }

    [Test]
    public void WithoutC_EveryCodeIsIllegal()
    {
        RiscVInstructionset table = RiscVInstructionset.For(Xlen.Rv32, IsaExtensions.M);
        Assert.That(table.DecodeCompressed(0x4505, out uint expanded), Is.Null);
        Assert.That(expanded, Is.EqualTo(0u));
    }

    [Test]
    public void DecodeCompressed_NamesTheMostSpecificPattern()
    {
        RiscVInstructionset table = RiscVInstructionset.For(Xlen.Rv32, IsaExtensions.C);
        Assert.That(table.DecodeCompressed(0x9002, out _), Is.EqualTo("c.ebreak"));
        Assert.That(table.DecodeCompressed(0x9502, out _), Is.EqualTo("c.jalr"));
        Assert.That(table.DecodeCompressed(0x952E, out _), Is.EqualTo("c.add"));
        Assert.That(table.DecodeCompressed(0x7139, out _), Is.EqualTo("c.addi16sp"));
        Assert.That(table.DecodeCompressed(0x6505, out _), Is.EqualTo("c.lui"));
        Assert.That(table.DecodeCompressed(0x8082, out _), Is.EqualTo("c.jr"));
        Assert.That(table.DecodeCompressed(0x852E, out _), Is.EqualTo("c.mv"));
    }

    // ── Execution ──────────────────────────────────────────────

    [Test]
    public void CompressedInstruction_AdvancesPcByTwo()
    {
        CpuRiscV cpu = Build(Xlen.Rv32);
        Run(cpu, 0x100, 0x4505);                       // c.li a0, 1
        Assert.That(cpu.Registers.State.PC, Is.EqualTo(0x102ul));
        Assert.That(cpu.Registers.State.X10, Is.EqualTo(1ul));
    }

    [Test]
    public void ThirtyTwoBitInstruction_AtTwoByteAddress_Runs()
    {
        CpuRiscV cpu = Build(Xlen.Rv32);
        cpu.Bus.WriteMemory16(0x102, 0x0513);           // addi a0, x0, 7: low parcel
        cpu.Bus.WriteMemory16(0x104, 0x0070);           // high parcel
        cpu.Registers.State.PC = 0x102;
        cpu.ExecuteOne();
        Assert.That(cpu.Registers.State.PC, Is.EqualTo(0x106ul));
        Assert.That(cpu.Registers.State.X10, Is.EqualTo(7ul));
    }

    [Test]
    public void CJal_LinksPcPlusTwo()
    {
        CpuRiscV cpu = Build(Xlen.Rv32);
        Run(cpu, 0x100, 0x2505);                       // c.jal +1568: imm[10] (bit 8), imm[9:8] = 10 (bits 10:9), imm[5] (bit 2)
        Assert.That(cpu.Registers.State.X1, Is.EqualTo(0x102ul));
        Assert.That(cpu.Registers.State.PC, Is.EqualTo(0x100ul + 1568));
    }

    [Test]
    public void CJalr_LinksPcPlusTwo()
    {
        CpuRiscV cpu = Build(Xlen.Rv64);
        cpu.Registers.State.X10 = 0x2002;
        Run(cpu, 0x100, 0x9502);                       // c.jalr a0
        Assert.That(cpu.Registers.State.X1, Is.EqualTo(0x102ul));
        Assert.That(cpu.Registers.State.PC, Is.EqualTo(0x2002ul));
    }

    [Test]
    public void CBeqz_BranchesFromItsOwnAddress()
    {
        CpuRiscV cpu = Build(Xlen.Rv32);
        Run(cpu, 0x100, 0xC501);                       // c.beqz a0, +8 with a0 = 0
        Assert.That(cpu.Registers.State.PC, Is.EqualTo(0x108ul));
    }

    [Test]
    public void Jal_ToTwoByteTarget_RunsWithC_TrapsWithout()
    {
        uint jal = EncJ(JAL, 0, 6);

        CpuRiscV withC = Build(Xlen.Rv32);
        withC.Bus.WriteMemory32(0x100, jal);
        withC.Registers.State.PC = 0x100;
        withC.ExecuteOne();
        Assert.That(withC.Registers.State.PC, Is.EqualTo(0x106ul));

        CpuRiscV withoutC = Build(Xlen.Rv32, IsaExtensions.M);
        withoutC.Bus.WriteMemory32(0x100, jal);
        withoutC.Registers.State.PC = 0x100;
        withoutC.ExecuteOne();
        Assert.That(withoutC.Registers.State.Csrs.Mcause, Is.EqualTo(MISALIGNED_FETCH));
        Assert.That(withoutC.Registers.State.Csrs.Mtval, Is.EqualTo(0x106ul));
    }

    [Test]
    public void ReservedCode_TrapsIllegal_WithSixteenBitsInMtval()
    {
        CpuRiscV cpu = Build(Xlen.Rv32);
        cpu.Bus.WriteMemory16(0x102, 0x0001);          // the parcel after must not leak into mtval
        Run(cpu, 0x100, 0x8000);                       // quadrant 0, funct3 100: reserved
        CSRFile csrs = cpu.Registers.State.Csrs;
        Assert.That(csrs.Mcause, Is.EqualTo(ILLEGAL_INSTRUCTION));
        Assert.That(csrs.Mtval, Is.EqualTo(0x8000ul));
        Assert.That(csrs.Mepc, Is.EqualTo(0x100ul));
        Assert.That(cpu.Registers.State.PC, Is.EqualTo(TrapVector));
    }

    [Test]
    public void WithoutC_SixteenBitCode_IsIllegal()
    {
        CpuRiscV cpu = Build(Xlen.Rv32, IsaExtensions.M);
        cpu.Bus.WriteMemory32(0x100, 0x00004505);      // c.li a0, 1 then a zero parcel
        cpu.Registers.State.PC = 0x100;
        cpu.ExecuteOne();
        Assert.That(cpu.Registers.State.Csrs.Mcause, Is.EqualTo(ILLEGAL_INSTRUCTION));
        Assert.That(cpu.Registers.State.X10, Is.EqualTo(0ul));
    }

    [Test]
    public void Mepc_KeepsBitOneWithC_ClearsItWithout()
    {
        CpuRiscV withC = Build(Xlen.Rv32);
        withC.Registers.State.Csrs.Write(CSRFile.MEPC, 0x1003);
        Assert.That(withC.Registers.State.Csrs.Read(CSRFile.MEPC), Is.EqualTo(0x1002ul));

        CpuRiscV withoutC = Build(Xlen.Rv32, IsaExtensions.M);
        withoutC.Registers.State.Csrs.Write(CSRFile.MEPC, 0x1003);
        Assert.That(withoutC.Registers.State.Csrs.Read(CSRFile.MEPC), Is.EqualTo(0x1000ul));
    }

    [Test]
    public void Misa_HasC()
    {
        CpuRiscV cpu = Build(Xlen.Rv32);
        Assert.That(cpu.Registers.State.Csrs.Read(CSRFile.MISA) & (1ul << ('C' - 'A')), Is.Not.EqualTo(0ul));
    }

    [Test]
    public void SecondParcelFault_ReportsItsAddress_MepcStaysOnTheInstruction()
    {
        // RV64: the first parcel sits at the top of the 32-bit address space, the second lies above it.
        CpuRiscV cpu = Build(Xlen.Rv64);
        cpu.Bus.WriteMemory16(0xFFFFFFFE, 0x0513);     // low parcel of a 32-bit addi
        cpu.Registers.State.PC = 0xFFFFFFFEul;
        cpu.ExecuteOne();
        CSRFile csrs = cpu.Registers.State.Csrs;
        Assert.That(csrs.Mcause, Is.EqualTo(INSTRUCTION_ACCESS_FAULT));
        Assert.That(csrs.Mtval, Is.EqualTo(0x1_0000_0000ul));
        Assert.That(csrs.Mepc, Is.EqualTo(0xFFFFFFFEul));
    }

    // ── Disassembly ────────────────────────────────────────────

    [Test]
    public void Disassembler_ShowsTheCompressedName()
    {
        CpuRiscV cpu = Build(Xlen.Rv32);
        Assert.That(cpu.Disassembler.DisassembleSingleInstruction(0, 0x4505u), Does.StartWith("c.li a0"));
        Assert.That(cpu.Disassembler.DisassembleSingleInstruction(0, 0x8082u), Does.StartWith("c.jr zero, 0(ra)"));
        Assert.That(cpu.Disassembler.DisassembleSingleInstruction(0, 0x8000u), Is.EqualTo("? 0x8000"));
    }

    [Test]
    public void Disassembler_StepsByInstructionLength()
    {
        CpuRiscV cpu = Build(Xlen.Rv32);
        cpu.Bus.WriteMemory16(0x100, 0x4505);                  // c.li a0, 1
        cpu.Bus.WriteMemory16(0x102, 0x0513);                  // addi a0, x0, 7 (two parcels)
        cpu.Bus.WriteMemory16(0x104, 0x0070);
        cpu.Bus.WriteMemory16(0x106, 0x8082);                  // c.jr ra
        System.Collections.Generic.Dictionary<uint, string> lines = cpu.Disassemble(0x100, 0x108);
        Assert.That(lines.Count, Is.EqualTo(3));
        Assert.That(lines[0x102], Does.StartWith("addi a0, zero, 7"));
        Assert.That(lines[0x106], Does.StartWith("c.jr"));
    }

    // ── Helpers ────────────────────────────────────────────────

    private static CpuRiscV Build(Xlen xlen, IsaExtensions extensions = IsaExtensions.M | IsaExtensions.C)
    {
        CpuRiscV cpu = new CpuRiscV(new TestBus(64 * 1024), xlen, extensions);
        cpu.Reset();
        cpu.Registers.State.Csrs.Write(CSRFile.MTVEC, TrapVector);
        return cpu;
    }

    private static void Run(CpuRiscV cpu, ulong pc, ushort code)
    {
        cpu.Bus.WriteMemory16((uint)pc, code);
        cpu.Registers.State.PC = pc;
        cpu.ExecuteOne();
    }

    private static uint Expand(Xlen xlen, uint code)
    {
        RiscVInstructionset.For(xlen, IsaExtensions.M | IsaExtensions.C).DecodeCompressed((ushort)code, out uint expanded);
        return expanded;
    }

    // The 32-bit instruction each code above stands for, from the fixture's encoders.
    private static uint Expected(uint code) => code switch
    {
        0x0001 => EncI(OP_IMM, 0, 0, 0, 0),
        0x4505 => EncI(OP_IMM, 10, 0, 0, 1),
        0x1141 => EncI(OP_IMM, 2, 0, 2, -16),
        0x0800 => EncI(OP_IMM, 8, 0, 2, 16),
        0x7139 => EncI(OP_IMM, 2, 0, 2, -64),
        0x6505 => EncU(LUI, 10, 0x1000),
        0x852E => EncR(OP, 10, 0, 0, 11, 0),
        0x952E => EncR(OP, 10, 0, 10, 11, 0),
        0x8D0D => EncR(OP, 10, 0, 10, 11, 0x20),
        0x8D2D => EncR(OP, 10, 4, 10, 11, 0),
        0x8D4D => EncR(OP, 10, 6, 10, 11, 0),
        0x8D6D => EncR(OP, 10, 7, 10, 11, 0),
        0x8105 => EncI(OP_IMM, 10, 5, 10, 1),
        0x8505 => EncI(OP_IMM, 10, 5, 10, 0x401),
        0x8905 => EncI(OP_IMM, 10, 7, 10, 1),
        0x0506 => EncI(OP_IMM, 10, 1, 10, 1),
        0x415C => EncI(LOAD, 15, 2, 10, 4),
        0x413C => EncI(LOAD, 15, 2, 10, 64),
        0xC15C => EncS(STORE, 2, 10, 15, 4),
        0x40B2 => EncI(LOAD, 1, 2, 2, 12),
        0xC606 => EncS(STORE, 2, 2, 1, 12),
        0xC501 => EncB(BRANCH, 0, 10, 0, 8),
        0xE501 => EncB(BRANCH, 1, 10, 0, 8),
        0xA011 => EncJ(JAL, 0, 4),
        0xBFFD => EncJ(JAL, 0, -2),
        0x8082 => EncI(JALR, 0, 0, 1, 0),
        0x9502 => EncI(JALR, 1, 0, 10, 0),
        0x9002 => 0x00100073u,
        _ => throw new System.ArgumentOutOfRangeException(nameof(code)),
    };

    private static uint ExpectedRv32(uint code) => code switch
    {
        0x2505 => EncJ(JAL, 1, 1568),
        _ => 0u,                                        // illegal on RV32
    };

    private static uint ExpectedRv64(uint code) => code switch
    {
        0x2505 => EncI(OP_IMM_32, 10, 0, 10, 1),
        0x650C => EncI(LOAD, 11, 3, 10, 8),
        0xE50C => EncS(STORE, 3, 10, 11, 8),
        0x60A2 => EncI(LOAD, 1, 3, 2, 8),
        0xE406 => EncS(STORE, 3, 2, 1, 8),
        0x9D0D => EncR(OP_32, 10, 0, 10, 11, 0x20),
        0x9D2D => EncR(OP_32, 10, 0, 10, 11, 0),
        0x9101 => EncI(OP_IMM, 10, 5, 10, 32),
        0x9505 => EncI(OP_IMM, 10, 5, 10, 0x400 | 33),
        0x1506 => EncI(OP_IMM, 10, 1, 10, 33),
        _ => throw new System.ArgumentOutOfRangeException(nameof(code)),
    };
}
