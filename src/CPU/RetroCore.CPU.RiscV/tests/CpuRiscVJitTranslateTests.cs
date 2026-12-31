//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   The RISC-V Instruction Set Manual, Volume I: Unprivileged ISA (20240411): RV32I and RV64I
//   integer instructions, and the M extension's table of results for division by zero and
//   signed overflow. RISC-V ISA Manual release 20260120, Vol I chapter 29 (Zbb, 29.1.9) for the
//   bit manipulation cases. Every expected value below is worked out from those rules by hand.
//

using System;
using System.Buffers.Binary;
using MachineBus = RetroCore.SystemBus.SystemBus;
using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// The JIT's translator (plan steps J4 and J5): RV64I and M integer code, integer loads and
/// stores, branches and jumps, run as generated x86-64 code. Each instruction gets the value the
/// spec gives, and every run matches the same instructions run one
/// <see cref="CpuRiscV.ExecuteOne"/> at a time, RAM included where the program stores.
/// </summary>
[TestFixture]
public class CpuRiscVJitTranslateTests : CpuRiscVTestFixture
{
    private const ulong Min = 0x8000_0000_0000_0000ul;
    private const ulong AllOnes = 0xFFFF_FFFF_FFFF_FFFFul;

    // The base register MemoryProgram's load into the next page needs.
    private const ulong MemoryProgramX12 = 0x800;

    private byte[] _ram = null!;
    private byte[] _referenceRam = null!;

    [SetUp]
    public override void SetUp()
    {
        if (!RetroCore.NativeCode.ExecutableMemory.IsSupported) Assert.Fail("the JIT runs only on x86-64 Windows and Linux; this host is neither");
        _cpu = NewHart(out _ram);
        _cpu.Use(new CpuOptions { Jit = CpuJit.On });
        _cpu.JitThreshold = 1;
    }

    // R-type: rd = x10, rs1 = x11, rs2 = x12. (opcode, funct3, funct7, rs1, rs2, rd from the spec)
    [TestCase(0x33u, 0u, 0x00u, 5ul, 7ul, 12ul, TestName = "ADD")]
    [TestCase(0x33u, 0u, 0x00u, AllOnes, 1ul, 0ul, TestName = "ADD wraps")]
    [TestCase(0x33u, 0u, 0x20u, 5ul, 7ul, 0xFFFF_FFFF_FFFF_FFFEul, TestName = "SUB")]
    [TestCase(0x33u, 1u, 0x00u, 1ul, 63ul, Min, TestName = "SLL by 63")]
    [TestCase(0x33u, 1u, 0x00u, 1ul, 64ul, 1ul, TestName = "SLL uses the low 6 bits of rs2")]
    [TestCase(0x33u, 2u, 0x00u, AllOnes, 1ul, 1ul, TestName = "SLT signed")]
    [TestCase(0x33u, 3u, 0x00u, AllOnes, 1ul, 0ul, TestName = "SLTU unsigned")]
    [TestCase(0x33u, 4u, 0x00u, 0xF0ul, 0xFFul, 0x0Ful, TestName = "XOR")]
    [TestCase(0x33u, 5u, 0x00u, Min, 63ul, 1ul, TestName = "SRL")]
    [TestCase(0x33u, 5u, 0x20u, Min, 63ul, AllOnes, TestName = "SRA")]
    [TestCase(0x33u, 6u, 0x00u, 0xF0ul, 0x0Ful, 0xFFul, TestName = "OR")]
    [TestCase(0x33u, 7u, 0x00u, 0xF0ul, 0x3Cul, 0x30ul, TestName = "AND")]
    [TestCase(0x3Bu, 0u, 0x00u, 0x7FFF_FFFFul, 1ul, 0xFFFF_FFFF_8000_0000ul, TestName = "ADDW sign-extends")]
    [TestCase(0x3Bu, 0u, 0x20u, 0ul, 1ul, AllOnes, TestName = "SUBW")]
    [TestCase(0x3Bu, 1u, 0x00u, 1ul, 31ul, 0xFFFF_FFFF_8000_0000ul, TestName = "SLLW")]
    [TestCase(0x3Bu, 1u, 0x00u, 1ul, 32ul, 1ul, TestName = "SLLW uses the low 5 bits of rs2")]
    [TestCase(0x3Bu, 5u, 0x00u, 0x8000_0000ul, 31ul, 1ul, TestName = "SRLW")]
    [TestCase(0x3Bu, 5u, 0x00u, 0x1_8000_0000ul, 0ul, 0xFFFF_FFFF_8000_0000ul, TestName = "SRLW by 0 sign-extends bit 31")]
    [TestCase(0x3Bu, 5u, 0x20u, 0x8000_0000ul, 31ul, AllOnes, TestName = "SRAW")]
    [TestCase(0x33u, 0u, 0x01u, 0x1_0000_0001ul, 0x1_0000_0001ul, 0x2_0000_0001ul, TestName = "MUL low 64 bits")]
    [TestCase(0x33u, 1u, 0x01u, Min, Min, 0x4000_0000_0000_0000ul, TestName = "MULH")]
    [TestCase(0x33u, 1u, 0x01u, AllOnes, AllOnes, 0ul, TestName = "MULH -1 x -1")]
    [TestCase(0x33u, 2u, 0x01u, AllOnes, AllOnes, AllOnes, TestName = "MULHSU -1 x (2^64-1)")]
    [TestCase(0x33u, 2u, 0x01u, 2ul, Min, 1ul, TestName = "MULHSU 2 x 2^63")]
    [TestCase(0x33u, 3u, 0x01u, AllOnes, AllOnes, 0xFFFF_FFFF_FFFF_FFFEul, TestName = "MULHU")]
    [TestCase(0x33u, 4u, 0x01u, 7ul, 0xFFFF_FFFF_FFFF_FFFEul, 0xFFFF_FFFF_FFFF_FFFDul, TestName = "DIV rounds toward zero")]
    [TestCase(0x33u, 4u, 0x01u, 7ul, 0ul, AllOnes, TestName = "DIV by zero")]
    [TestCase(0x33u, 4u, 0x01u, Min, AllOnes, Min, TestName = "DIV overflow")]
    [TestCase(0x33u, 5u, 0x01u, 7ul, 0ul, AllOnes, TestName = "DIVU by zero")]
    [TestCase(0x33u, 5u, 0x01u, AllOnes, 2ul, 0x7FFF_FFFF_FFFF_FFFFul, TestName = "DIVU")]
    [TestCase(0x33u, 6u, 0x01u, 7ul, 0xFFFF_FFFF_FFFF_FFFEul, 1ul, TestName = "REM takes the dividend's sign")]
    [TestCase(0x33u, 6u, 0x01u, 0xFFFF_FFFF_FFFF_FFF9ul, 2ul, AllOnes, TestName = "REM of -7 by 2")]
    [TestCase(0x33u, 6u, 0x01u, 7ul, 0ul, 7ul, TestName = "REM by zero")]
    [TestCase(0x33u, 6u, 0x01u, Min, AllOnes, 0ul, TestName = "REM overflow")]
    [TestCase(0x33u, 7u, 0x01u, 7ul, 0ul, 7ul, TestName = "REMU by zero")]
    [TestCase(0x33u, 7u, 0x01u, 7ul, 4ul, 3ul, TestName = "REMU")]
    [TestCase(0x3Bu, 0u, 0x01u, 0x7FFF_FFFFul, 2ul, 0xFFFF_FFFF_FFFF_FFFEul, TestName = "MULW sign-extends")]
    [TestCase(0x3Bu, 4u, 0x01u, 0x8000_0000ul, 0xFFFF_FFFFul, 0xFFFF_FFFF_8000_0000ul, TestName = "DIVW overflow")]
    [TestCase(0x3Bu, 4u, 0x01u, 7ul, 0ul, AllOnes, TestName = "DIVW by zero")]
    [TestCase(0x3Bu, 5u, 0x01u, 0xFFFF_FFFFul, 1ul, AllOnes, TestName = "DIVUW sign-extends")]
    [TestCase(0x3Bu, 5u, 0x01u, 7ul, 0x1_0000_0000ul, AllOnes, TestName = "DIVUW by zero in the low 32 bits")]
    [TestCase(0x3Bu, 6u, 0x01u, 0x8000_0000ul, 0xFFFF_FFFFul, 0ul, TestName = "REMW overflow")]
    [TestCase(0x3Bu, 6u, 0x01u, 0xFFFF_FFF9ul, 0ul, 0xFFFF_FFFF_FFFF_FFF9ul, TestName = "REMW by zero")]
    [TestCase(0x3Bu, 7u, 0x01u, 0x8000_0005ul, 0ul, 0xFFFF_FFFF_8000_0005ul, TestName = "REMUW by zero sign-extends")]
    [TestCase(0x3Bu, 7u, 0x01u, 5ul, 3ul, 2ul, TestName = "REMUW")]
    public void RType_GivesTheSpecValue(uint opcode, uint funct3, uint funct7, ulong rs1, ulong rs2, ulong expected)
    {
        RunOne(EncR(opcode, 10, funct3, 11, 12, funct7), rs1, rs2, expected);
    }

    // I-type: rd = x10, rs1 = x11.
    [TestCase(0x13u, 0u, -1, 5ul, 4ul, TestName = "ADDI")]
    [TestCase(0x13u, 2u, -1, 0ul, 0ul, TestName = "SLTI 0 < -1 is false")]
    [TestCase(0x13u, 3u, -1, 5ul, 1ul, TestName = "SLTIU compares with the sign-extended imm unsigned")]
    [TestCase(0x13u, 4u, -1, 0xF0ul, 0xFFFF_FFFF_FFFF_FF0Ful, TestName = "XORI -1 is NOT")]
    [TestCase(0x13u, 6u, 0x0F, 0xF0ul, 0xFFul, TestName = "ORI")]
    [TestCase(0x13u, 7u, -16, 0xFFul, 0xF0ul, TestName = "ANDI")]
    [TestCase(0x13u, 1u, 63, 1ul, Min, TestName = "SLLI 63")]
    [TestCase(0x13u, 5u, 63, Min, 1ul, TestName = "SRLI 63")]
    [TestCase(0x13u, 5u, 0x400 | 63, Min, AllOnes, TestName = "SRAI 63")]
    [TestCase(0x1Bu, 0u, 1, 0x7FFF_FFFFul, 0xFFFF_FFFF_8000_0000ul, TestName = "ADDIW sign-extends")]
    [TestCase(0x1Bu, 0u, 0, 0x1_2345_6789ul, 0x2345_6789ul, TestName = "ADDIW 0 is SEXT.W")]
    [TestCase(0x1Bu, 1u, 31, 1ul, 0xFFFF_FFFF_8000_0000ul, TestName = "SLLIW")]
    [TestCase(0x1Bu, 5u, 4, 0x8000_0000ul, 0x0800_0000ul, TestName = "SRLIW")]
    [TestCase(0x1Bu, 5u, 0x400 | 4, 0x8000_0000ul, 0xFFFF_FFFF_F800_0000ul, TestName = "SRAIW")]
    public void IType_GivesTheSpecValue(uint opcode, uint funct3, int imm, ulong rs1, ulong expected)
    {
        RunOne(EncI(opcode, 10, funct3, 11, imm), rs1, 0, expected);
    }

    // Zbb with two sources: the instruction's match, rd = x10, rs1 = x11, rs2 = x12. Values from
    // Vol I chapter 29 (29.1.9), worked out by hand.
    [TestCase(0x40007033u, 0xFF00_FF00_FF00_FF00ul, 0x0F0F_0F0F_0F0F_0F0Ful, 0xF000_F000_F000_F000ul, TestName = "ANDN")]
    [TestCase(0x40006033u, 0ul, 0xFFFF_FFFF_FFFF_FFF0ul, 0xFul, TestName = "ORN")]
    [TestCase(0x40004033u, 0xF0ul, 0x0Ful, 0xFFFF_FFFF_FFFF_FF00ul, TestName = "XNOR")]
    [TestCase(0x0A006033u, AllOnes, 1ul, 1ul, TestName = "MAX signed")]
    [TestCase(0x0A007033u, AllOnes, 1ul, AllOnes, TestName = "MAXU unsigned")]
    [TestCase(0x0A004033u, AllOnes, 1ul, AllOnes, TestName = "MIN signed")]
    [TestCase(0x0A005033u, AllOnes, 1ul, 1ul, TestName = "MINU unsigned")]
    [TestCase(0x60001033u, 0x8000_0000_0000_0001ul, 1ul, 3ul, TestName = "ROL")]
    [TestCase(0x60001033u, 0x8000_0000_0000_0001ul, 65ul, 3ul, TestName = "ROL uses the low 6 bits of rs2")]
    [TestCase(0x60005033u, 1ul, 1ul, Min, TestName = "ROR")]
    [TestCase(0x6000103Bu, 0x4000_0000ul, 1ul, 0xFFFF_FFFF_8000_0000ul, TestName = "ROLW sign-extends")]
    [TestCase(0x6000103Bu, 0x8000_0001ul, 33ul, 3ul, TestName = "ROLW uses the low 5 bits of rs2")]
    [TestCase(0x6000503Bu, 0xFFFF_FFFF_0000_0002ul, 1ul, 1ul, TestName = "RORW ignores the high word")]
    [TestCase(0x6000503Bu, 1ul, 1ul, 0xFFFF_FFFF_8000_0000ul, TestName = "RORW sign-extends")]
    public void ZbbTwoSources_GivesTheSpecValue(uint match, ulong rs1, ulong rs2, ulong expected)
    {
        RunOne(match | (10u << 7) | (11u << 15) | (12u << 20), rs1, rs2, expected);
    }

    // Zbb with one source (the rs2 field is part of the encoding, or the shift amount): rd = x10,
    // rs1 = x11.
    [TestCase(0x60001013u, 0ul, 64ul, TestName = "CLZ of 0 is 64")]
    [TestCase(0x60001013u, 1ul, 63ul, TestName = "CLZ of 1")]
    [TestCase(0x60001013u, Min, 0ul, TestName = "CLZ of bit 63")]
    [TestCase(0x60101013u, 0ul, 64ul, TestName = "CTZ of 0 is 64")]
    [TestCase(0x60101013u, Min, 63ul, TestName = "CTZ of bit 63")]
    [TestCase(0x60101013u, 8ul, 3ul, TestName = "CTZ of 8")]
    [TestCase(0x60201013u, AllOnes, 64ul, TestName = "CPOP of all ones")]
    [TestCase(0x60201013u, 0ul, 0ul, TestName = "CPOP of 0")]
    [TestCase(0x6000101Bu, 0ul, 32ul, TestName = "CLZW of 0 is 32")]
    [TestCase(0x6000101Bu, 0xFFFF_FFFF_0000_0001ul, 31ul, TestName = "CLZW ignores the high word")]
    [TestCase(0x6000101Bu, 0x8000_0000ul, 0ul, TestName = "CLZW of bit 31")]
    [TestCase(0x6010101Bu, 0xFFFF_FFFF_0000_0000ul, 32ul, TestName = "CTZW of a 0 low word is 32")]
    [TestCase(0x6010101Bu, 0x10ul, 4ul, TestName = "CTZW of 0x10")]
    [TestCase(0x6020101Bu, 0xFFFF_FFFF_0000_000Ful, 4ul, TestName = "CPOPW counts the low word")]
    [TestCase(0x60401013u, 0x80ul, 0xFFFF_FFFF_FFFF_FF80ul, TestName = "SEXT.B")]
    [TestCase(0x60401013u, 0x17Ful, 0x7Ful, TestName = "SEXT.B keeps only the low byte")]
    [TestCase(0x60501013u, 0x8000ul, 0xFFFF_FFFF_FFFF_8000ul, TestName = "SEXT.H")]
    [TestCase(0x0800403Bu, AllOnes, 0xFFFFul, TestName = "ZEXT.H")]
    [TestCase(0x28705013u, 0x0001_0080_0000_7F00ul, 0x00FF_00FF_0000_FF00ul, TestName = "ORC.B")]
    [TestCase(0x28705013u, 0x0101_0101_0101_0101ul, AllOnes, TestName = "ORC.B of all low bits")]
    [TestCase(0x28705013u, 0ul, 0ul, TestName = "ORC.B of 0")]
    [TestCase(0x6B805013u, 0x0102_0304_0506_0708ul, 0x0807_0605_0403_0201ul, TestName = "REV8")]
    [TestCase(0x60105013u, 1ul, Min, TestName = "RORI 1")]
    [TestCase(0x63F05013u, 1ul, 2ul, TestName = "RORI 63 uses shamt bit 5")]
    [TestCase(0x6010501Bu, 1ul, 0xFFFF_FFFF_8000_0000ul, TestName = "RORIW sign-extends")]
    [TestCase(0x6010501Bu, 0xFFFF_FFFF_0000_0002ul, 1ul, TestName = "RORIW ignores the high word")]
    public void ZbbOneSource_GivesTheSpecValue(uint word, ulong rs1, ulong expected)
    {
        RunOne(word | (10u << 7) | (11u << 15), rs1, 0, expected);
    }

    // FENCE does nothing in this hart, whatever its fields hold: rd = x10 here must stay 0.
    [TestCase(0x0FF0000Fu, TestName = "FENCE iorw, iorw")]
    [TestCase(0x8330000Fu, TestName = "FENCE.TSO")]
    [TestCase(0x0100000Fu, TestName = "PAUSE")]
    public void Fence_RunsInTheBlock_AndChangesNothing(uint word)
    {
        RunOne(word | (10u << 7) | (11u << 15), 0x1234ul, 0, 0);
    }

    [Test]
    public void FenceI_IsNotTranslated()
    {
        uint[] program = { 0x0000100Fu, EncJ(0x6F, 0, 0) };   // FENCE.I
        Put(program);
        _cpu.RunAhead(2);
        Assert.That(_cpu.JitSteps, Is.EqualTo(0L), "FENCE.I ends the block before itself");
    }

    [Test]
    public void AZbbWord_OnAHartWithoutZbb_IsNotTranslated_AndTraps()
    {
        MachineBus bus = new MachineBus();
        byte[] ram = new byte[0x1_0000];
        bus.InstallFastMemory(0, (uint)ram.Length - 1, ram, false, "RAM");
        CpuRiscV plain = new CpuRiscV(bus, CpuLevel.RV64GC);
        plain.Reset();
        plain.DirectRam = bus.OpenDirectWindow(0);
        plain.Use(new CpuOptions { Jit = CpuJit.On });
        plain.JitThreshold = 1;
        WriteWords(ram, new[] { 0x60001013u | (10u << 7) | (11u << 15), EncJ(0x6F, 0, 0) });   // CLZ x10, x11
        plain.RunAhead(2);
        Assert.That(plain.JitSteps, Is.EqualTo(0L), "nothing ran as generated code");
        Assert.That(plain.State.Csrs.Mcause, Is.EqualTo(2ul), "an illegal instruction");
    }

    [Test]
    public void Lui_SignExtendsBit31_AndAuipcAddsThePc()
    {
        RunOne(EncU(0x37, 10, unchecked((int)0x8000_0000u)), 0, 0, 0xFFFF_FFFF_8000_0000ul);
        // AUIPC at 0: pc 0 plus 0x1000.
        _cpu = NewHart(out _ram);
        _cpu.Use(new CpuOptions { Jit = CpuJit.On });
        _cpu.JitThreshold = 1;
        RunOne(EncU(0x17, 10, 0x1000), 0, 0, 0x1000ul);
    }

    [Test]
    public void AWriteToX0_IsCountedButLeavesX0Zero()
    {
        RunOne(EncI(0x13, 0, 0, 0, 5), 0, 0, 0);
        Assert.That(_cpu.State.X0, Is.EqualTo(0ul));
    }

    [Test]
    public void ALoop_RunsInTheBlock_ExactlyAsSingleSteps()
    {
        // 0x00 ADDI x10, x10, 1 / 0x04 BLT x10, x11, -4 / 0x08 JAL x0, 0 (here forever)
        uint[] program = { EncI(0x13, 10, 0, 10, 1), EncB(0x63, 4, 10, 11, -4), EncJ(0x6F, 0, 0) };
        Put(program);
        _cpu.State.X11 = 1000;
        CpuRiscV reference = Reference(program);
        reference.State.X11 = 1000;

        int ran = _cpu.RunAhead(100_000);

        Assert.That(ran, Is.EqualTo(100_000), "the block ran its whole budget");
        Step(reference, ran);
        Same(reference);
        Assert.That(_cpu.State.X10, Is.EqualTo(1000ul));
        Assert.That(_cpu.State.PC, Is.EqualTo(8ul));
        Assert.That(_cpu.JitSteps, Is.EqualTo(100_000L));
    }

    [Test]
    public void EveryBudget_StopsAfterExactlyAsManyInstructions_AsSingleStepsWould()
    {
        uint[] program = MixedProgram();
        for (int budget = 2; budget < 60; budget++)
        {
            _cpu = NewHart(out _ram);
            _cpu.Use(new CpuOptions { Jit = CpuJit.On });
            _cpu.JitThreshold = 1;
            Put(program);
            CpuRiscV reference = Reference(program);

            int ran = _cpu.RunAhead(budget);

            Assert.That(ran, Is.LessThanOrEqualTo(budget), "budget " + budget);
            Step(reference, ran);
            Same(reference, "budget " + budget);
        }
    }

    [Test]
    public void ALongRun_OfManyBlockCalls_EndsExactlyWhereSingleStepsDo()
    {
        uint[] program = MixedProgram();
        Put(program);
        CpuRiscV reference = Reference(program);
        int done = 0;
        int budget = 3;
        while (done < 20_000)
        {
            int ran = _cpu.RunAhead(budget);
            done += ran;
            budget = budget * 7 % 97 + 2;   // budgets of all sizes
        }
        Step(reference, done);
        Same(reference);
        Assert.That(_cpu.JitSteps, Is.GreaterThan(done / 2), "most of it ran as generated code");
    }

    [Test]
    public void Jalr_LeavesWithPcAtTheTarget_BitZeroCleared_AndTheLink()
    {
        _cpu.State.X11 = 0x101;
        Put(new[] { EncI(0x67, 1, 0, 11, 0x10) });   // JALR x1, 0x10(x11)
        int ran = _cpu.RunAhead(10);
        Assert.That(ran, Is.EqualTo(1));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x110ul));
        Assert.That(_cpu.State.X1, Is.EqualTo(4ul));
        Assert.That(_cpu.JitSteps, Is.EqualTo(1L));
    }

    [Test]
    public void ABranchOutOfTheBlock_LeavesWithPcAtItsTarget()
    {
        // ADDI x10, x0, 1 / BEQ x0, x0, +0xFFC (to 0x1000, the next page)
        Put(new[] { EncI(0x13, 10, 0, 0, 1), EncB(0x63, 0, 0, 0, 0xFFC) });
        int ran = _cpu.RunAhead(10);
        Assert.That(ran, Is.EqualTo(2));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1000ul));
        Assert.That(_cpu.State.X10, Is.EqualTo(1ul));
        Assert.That(_cpu.JitSteps, Is.EqualTo(2L));
    }

    [Test]
    public void ALoadWhosePageIsNotInTheTable_LeavesBeforeIt_AndRunsInTheBlockOnceTheHartHasMadeIt()
    {
        // ADDI x10, x0, 5 / LD x12, 0x400(x0) / ADDI x10, x10, 1 / JAL x0, 0
        uint[] program = { EncI(0x13, 10, 0, 0, 5), EncI(0x03, 12, 3, 0, 0x400), EncI(0x13, 10, 0, 10, 1), EncJ(0x6F, 0, 0) };
        Put(program);
        _ram[0x400] = 0x42;

        int ran = _cpu.RunAhead(10);
        Assert.That(ran, Is.EqualTo(1), "the table is empty: the block left before the load, after the ADDI");
        Assert.That(_cpu.State.PC, Is.EqualTo(4ul));
        Assert.That(_cpu.JitSteps, Is.EqualTo(1L));

        // The decoded run from the load makes it, which puts its page in the table.
        _cpu.RunAhead(10);
        Assert.That(_cpu.State.X12, Is.EqualTo(0x42ul));

        _cpu.State.PC = 0;
        _cpu.State.X12 = 0;
        long before = _cpu.JitSteps;
        ran = _cpu.RunAhead(4);
        Assert.That(ran, Is.EqualTo(4));
        Assert.That(_cpu.JitSteps - before, Is.EqualTo(4L), "the load ran in the block");
        Assert.That(_cpu.State.X12, Is.EqualTo(0x42ul));
        Assert.That(_cpu.State.X10, Is.EqualTo(6ul));
    }

    // Memory at 0x800 holds 81 82 83 84 85 86 87 88; little-endian, so a word there is 0x84838281.
    [TestCase(0u, 0xFFFF_FFFF_FFFF_FF81ul, TestName = "LB sign-extends")]
    [TestCase(1u, 0xFFFF_FFFF_FFFF_8281ul, TestName = "LH sign-extends")]
    [TestCase(2u, 0xFFFF_FFFF_8483_8281ul, TestName = "LW sign-extends")]
    [TestCase(3u, 0x8887_8685_8483_8281ul, TestName = "LD")]
    [TestCase(4u, 0x81ul, TestName = "LBU zero-extends")]
    [TestCase(5u, 0x8281ul, TestName = "LHU zero-extends")]
    [TestCase(6u, 0x8483_8281ul, TestName = "LWU zero-extends")]
    public void Load_InTheBlock_GivesTheSpecValue(uint funct3, ulong expected)
    {
        for (int i = 0; i < 8; i++) _ram[0x800 + i] = (byte)(0x81 + i);
        // x11 = 0x810 and offset -16: the offset is signed.
        RunMemory(EncI(0x03, 10, funct3, 11, -16), 0x810, 0);
        Assert.That(_cpu.State.X10, Is.EqualTo(expected), $"rd: 0x{_cpu.State.X10:X} against the spec's 0x{expected:X}");
    }

    [TestCase(0u, new byte[] { 0x88, 0xEE, 0xEE, 0xEE, 0xEE, 0xEE, 0xEE, 0xEE, 0xEE }, TestName = "SB writes the low byte")]
    [TestCase(1u, new byte[] { 0x88, 0x77, 0xEE, 0xEE, 0xEE, 0xEE, 0xEE, 0xEE, 0xEE }, TestName = "SH writes the low two bytes")]
    [TestCase(2u, new byte[] { 0x88, 0x77, 0x66, 0x55, 0xEE, 0xEE, 0xEE, 0xEE, 0xEE }, TestName = "SW writes the low four bytes")]
    [TestCase(3u, new byte[] { 0x88, 0x77, 0x66, 0x55, 0x44, 0x33, 0x22, 0x11, 0xEE }, TestName = "SD writes all eight")]
    public void Store_InTheBlock_WritesTheSpecBytes(uint funct3, byte[] expected)
    {
        for (int i = 0; i < 9; i++) _ram[0x800 + i] = 0xEE;
        // SB/SH/SW/SD x12, 16(x11) with x11 = 0x7F0.
        RunMemory(EncS(0x23, funct3, 11, 12, 16), 0x7F0, 0x1122_3344_5566_7788ul);
        for (int i = 0; i < 9; i++)
        {
            Assert.That(_ram[0x800 + i], Is.EqualTo(expected[i]), $"byte {i}");
        }
    }

    [Test]
    public void AMisalignedLoadInsideItsPage_RunsInTheBlock_AndGivesTheSpecValue()
    {
        for (int i = 0; i < 8; i++) _ram[0x800 + i] = (byte)(0x81 + i);
        uint[] program = { EncI(0x03, 10, 2, 11, 0), EncJ(0x6F, 0, 0) };   // LW x10, 0(x11)
        Put(program);
        _cpu.State.X11 = 0x800;
        _cpu.RunAhead(2);   // the aligned load puts the page in the table

        _cpu.State.PC = 0;
        _cpu.State.X11 = 0x802;
        long before = _cpu.JitSteps;
        CpuRiscV reference = Reference(program);
        CopyRam(reference);
        reference.State.X11 = 0x802;
        int ran = _cpu.RunAhead(2);
        Step(reference, ran);

        Assert.That(_cpu.JitSteps - before, Is.EqualTo(2L), "the misaligned load and the jump ran in the block");
        Assert.That(_cpu.State.X10, Is.EqualTo(0xFFFF_FFFF_8685_8483ul), "bytes 0x802 to 0x805, little-endian, sign-extended");
        Assert.That(_cpu.State.PC, Is.EqualTo(reference.State.PC));
        Assert.That(_cpu.State.X10, Is.EqualTo(reference.State.X10));
    }

    [Test]
    public void AMisalignedStoreInsideItsPage_RunsInTheBlock_AndWritesTheSpecBytes()
    {
        for (int i = 0; i < 16; i++) _ram[0x800 + i] = 0xEE;
        uint[] program = { EncS(0x23, 3, 11, 12, 0), EncJ(0x6F, 0, 0) };   // SD x12, 0(x11)
        Put(program);
        _cpu.State.X11 = 0x800;
        _cpu.RunAhead(2);   // the aligned store puts the page in the table

        for (int i = 0; i < 16; i++) _ram[0x800 + i] = 0xEE;
        _cpu.State.PC = 0;
        _cpu.State.X11 = 0x803;
        _cpu.State.X12 = 0x1122_3344_5566_7788ul;
        long before = _cpu.JitSteps;
        CpuRiscV reference = Reference(program);
        CopyRam(reference);
        reference.State.X11 = 0x803;
        reference.State.X12 = 0x1122_3344_5566_7788ul;
        int ran = _cpu.RunAhead(2);
        Step(reference, ran);

        Assert.That(_cpu.JitSteps - before, Is.EqualTo(2L), "the misaligned store and the jump ran in the block");
        byte[] expected = { 0xEE, 0xEE, 0xEE, 0x88, 0x77, 0x66, 0x55, 0x44, 0x33, 0x22, 0x11, 0xEE };
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.That(_ram[0x800 + i], Is.EqualTo(expected[i]), $"byte 0x{0x800 + i:X}");
        }
        Assert.That(_cpu.State.PC, Is.EqualTo(reference.State.PC));
        SameRam(reference);
    }

    [Test]
    public void APageWrittenOnlyByMisalignedStores_EntersTheStoreTable_AndTheNextPassRunsInTheBlock()
    {
        uint[] program = { EncS(0x23, 3, 11, 12, 0), EncJ(0x6F, 0, 0) };   // SD x12, 0(x11)
        Put(program);
        for (int i = 0; i < 12; i++) _ram[0x800 + i] = 0xEE;
        _cpu.State.X11 = 0x803;
        _cpu.State.X12 = 0x1122_3344_5566_7788ul;

        // First pass: the page is in no table, so the block leaves at the store and the hart
        // makes it, one byte at a time, straight in the RAM array.
        int ran = _cpu.RunAhead(2);
        Assert.That(_cpu.JitSteps, Is.EqualTo(0L), "the first store left the block");

        // Second pass: the hart's misaligned store put the page in the store table.
        _cpu.State.PC = 0;
        ran += _cpu.RunAhead(2);
        Assert.That(_cpu.JitSteps, Is.EqualTo(2L), "the store and the jump ran in the block");

        byte[] expected = { 0xEE, 0xEE, 0xEE, 0x88, 0x77, 0x66, 0x55, 0x44, 0x33, 0x22, 0x11, 0xEE };
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.That(_ram[0x800 + i], Is.EqualTo(expected[i]), $"byte 0x{0x800 + i:X}");
        }
        Assert.That(ran, Is.EqualTo(4), "two passes of two");
    }

    [Test]
    public void ABlockWhoseFirstSegmentDoesNotFitTheBudget_IsNotCalled_AndTheHartRunsTheSteps()
    {
        // Four ADDIs then JAL x0, -16: one segment of five instructions at the start.
        uint[] program = { EncI(0x13, 10, 0, 10, 1), EncI(0x13, 11, 0, 11, 2), EncI(0x13, 12, 0, 12, 3), EncI(0x13, 13, 0, 13, 4), EncJ(0x6F, 0, -16) };
        Put(program);
        CpuRiscV reference = Reference(program);
        int ran = _cpu.RunAhead(5);   // makes the block (threshold 1) and runs it
        Assert.That(_cpu.JitSteps, Is.EqualTo(5L), "the whole segment ran in the block");

        long calls = _cpu.JitBlockCalls;
        ran += _cpu.RunAhead(3);
        Assert.That(_cpu.JitBlockCalls, Is.EqualTo(calls), "with 3 steps left the block of 5 was not called");
        Assert.That(_cpu.JitSteps, Is.EqualTo(5L), "nothing more ran as generated code");
        Assert.That(ran, Is.EqualTo(8), "the hart ran the 3 steps itself");

        Step(reference, ran);
        Same(reference);
    }

    [Test]
    public void AnAccessThatRunsIntoTheNextPage_LeavesTheBlock_AndTheHartMakesIt()
    {
        for (int i = 0; i < 8; i++) _ram[0xFFC + i] = (byte)(0x81 + i);
        uint[] program = { EncI(0x03, 10, 2, 11, 0), EncJ(0x6F, 0, 0) };   // LW x10, 0(x11)
        Put(program);
        _cpu.State.X11 = 0xFFC;
        _cpu.RunAhead(2);   // the aligned load puts the first page in the table
        _cpu.State.PC = 0;
        _cpu.State.X11 = 0x1000;
        _cpu.RunAhead(2);   // and this one the second

        _cpu.State.PC = 0;
        _cpu.State.X11 = 0xFFE;
        long before = _cpu.JitSteps;
        CpuRiscV reference = Reference(program);
        CopyRam(reference);
        reference.State.X11 = 0xFFE;
        int ran = _cpu.RunAhead(2);
        Step(reference, ran);

        Assert.That(_cpu.JitSteps - before, Is.EqualTo(0L), "the block left before the load that runs from 0xFFE into the next page");
        Assert.That(_cpu.State.X10, Is.EqualTo(0xFFFF_FFFF_8685_8483ul), "the hart made it: bytes 0xFFE to 0x1001");
        Assert.That(_cpu.State.PC, Is.EqualTo(reference.State.PC));
        Assert.That(_cpu.State.X10, Is.EqualTo(reference.State.X10));
    }

    [Test]
    public void ALoadOutsideTheRamWindow_IsNeverMadeInTheBlock_AndGoesThroughTheBus()
    {
        // ADDI x10, x0, 1 / LD x12, 0(x11) / JAL x0, 0, with x11 just past the 64 KiB of RAM. The
        // test bus has no memory map, so the bus answers there (with no fault); the access is not
        // straight in the RAM array, so its page never enters the table.
        uint[] program = { EncI(0x13, 10, 0, 0, 1), EncI(0x03, 12, 3, 11, 0), EncJ(0x6F, 0, 0) };
        Put(program);
        _cpu.State.X11 = 0x1_0000;
        CpuRiscV reference = Reference(program);
        reference.State.X11 = 0x1_0000;

        int ran = 0;
        for (int pass = 0; pass < 3; pass++)
        {
            _cpu.State.PC = 0;
            reference.State.PC = 0;
            long before = _cpu.JitSteps;
            int r = _cpu.RunAhead(3);
            Step(reference, r);
            ran += r;
            Assert.That(_cpu.JitSteps - before, Is.EqualTo(1L), $"pass {pass}: only the ADDI ran in the block");
        }
        Same(reference);
        Assert.That(_cpu.State.Csrs.Mcause, Is.EqualTo(reference.State.Csrs.Mcause), "mcause");
    }

    [Test]
    public void AChangeOfTheLoadPrivilege_EmptiesTheTables_SoTheLoadIsCheckedByPmpAgain()
    {
        uint[] program = { EncI(0x03, 10, 3, 11, 0), EncJ(0x6F, 0, 0) };   // LD x10, 0(x11)
        Put(program);
        _cpu.State.X11 = 0x800;
        _cpu.RunAhead(2);
        _cpu.State.PC = 0;
        long before = _cpu.JitSteps;
        _cpu.RunAhead(2);
        Assert.That(_cpu.JitSteps - before, Is.EqualTo(2L), "in M-mode the load runs in the block");

        // mstatus.MPRV = 1 with MPP = U: fetches stay M-mode, loads and stores are made as U-mode
        // (Vol II, "Memory Privilege in mstatus Register"). With PMP implemented and no entry
        // set, a U-mode access is refused (Vol II, "Physical Memory Protection"), so the entry
        // made in M-mode must not let the load through.
        _cpu.State.PC = 0;
        _cpu.State.Csrs.Mstatus = (_cpu.State.Csrs.Mstatus & ~CSRFile.MSTATUS_MPP) | CSRFile.MSTATUS_MPRV;
        before = _cpu.JitSteps;
        int ran = _cpu.RunAhead(2);
        Assert.That(_cpu.JitSteps - before, Is.EqualTo(0L), "the load did not run in the block");
        Assert.That(ran, Is.EqualTo(1), "the faulting load is the one step");
        Assert.That(_cpu.State.Csrs.Mcause, Is.EqualTo(5ul), "a load access fault");
        Assert.That(_cpu.State.Csrs.Mepc, Is.EqualTo(0ul), "at the load");
    }

    [Test]
    public void EveryBudget_OfAProgramWithLoadsAndStores_StopsExactlyWhereSingleStepsDo()
    {
        uint[] program = MemoryProgram();
        for (int budget = 2; budget < 90; budget++)
        {
            _cpu = NewHart(out _ram);
            _cpu.Use(new CpuOptions { Jit = CpuJit.On });
            _cpu.JitThreshold = 1;
            Put(program);
            CpuRiscV reference = Reference(program);
            _cpu.State.X12 = MemoryProgramX12;
            reference.State.X12 = MemoryProgramX12;

            // Two passes: the first fills the tables, the second runs the loads and stores in the
            // block; misses in the middle of a segment happen in the first.
            int ran = _cpu.RunAhead(budget);
            ran += _cpu.RunAhead(budget);

            Step(reference, ran);
            Same(reference, "budget " + budget);
            SameRam(reference, "budget " + budget);
        }
    }

    [Test]
    public void ALongRun_OfAProgramWithLoadsAndStores_EndsExactlyWhereSingleStepsDo()
    {
        uint[] program = MemoryProgram();
        Put(program);
        CpuRiscV reference = Reference(program);
        _cpu.State.X12 = MemoryProgramX12;
        reference.State.X12 = MemoryProgramX12;
        int done = 0;
        int budget = 3;
        while (done < 20_000)
        {
            done += _cpu.RunAhead(budget);
            budget = budget * 7 % 97 + 2;
        }
        Step(reference, done);
        Same(reference);
        SameRam(reference);
        Assert.That(_cpu.JitSteps, Is.GreaterThan(done / 2), "most of it ran as generated code");
    }

    [Test]
    public void ChangedCode_IsTranslatedAgain()
    {
        Put(new[] { EncI(0x13, 10, 0, 0, 5), EncJ(0x6F, 0, 0) });
        _cpu.RunAhead(2);
        Assert.That(_cpu.State.X10, Is.EqualTo(5ul));
        long made = _cpu.JitBlocksMade;

        Put(new[] { EncI(0x13, 10, 0, 0, 9), EncJ(0x6F, 0, 0) });
        _cpu.State.PC = 0;
        _cpu.RunAhead(2);

        Assert.That(_cpu.State.X10, Is.EqualTo(9ul), "the new instruction ran, not the old code");
        Assert.That(_cpu.JitBlocksMade, Is.EqualTo(made + 1));
    }

    [Test]
    public void AJumpToABlockInTheSamePage_GoesOnInTheSameCall()
    {
        uint[] program = TwoBlockProgram(0x100);
        Put(program);
        CpuRiscV reference = Reference(program);

        int ran = _cpu.RunAhead(1000);

        Assert.That(ran, Is.EqualTo(1000));
        Step(reference, ran);
        Same(reference);
        // The first call runs the block at 0x000 (the one at 0x100 has no code yet). The second
        // runs the block at 0x100, whose JAL exit leaves through its patch site the first time;
        // the lookup that finds the block at 0x000 writes the direct jump there. The third runs
        // the block at 0x000, whose exit, kept unpatched in the first call (no code at 0x100
        // then), leaves once more and is patched; from there on both go straight into each other.
        Assert.That(_cpu.JitBlockCalls, Is.EqualTo(3L), "three calls");
        Assert.That(_cpu.JitExitsPatched, Is.EqualTo(2L), "both JAL exits turned into direct jumps");
        Assert.That(_cpu.JitChains, Is.EqualTo(498L), "jumps from one block into the other");
        Assert.That(_cpu.JitSteps, Is.EqualTo(1000L));
    }

    [Test]
    public void AJumpToABlockInAnotherPage_GoesOnInTheSameCall_OnceThePageIsKnown()
    {
        uint[] program = TwoBlockProgram(0x1000);
        Put(program);
        CpuRiscV reference = Reference(program);

        int ran = _cpu.RunAhead(1000);

        Assert.That(ran, Is.EqualTo(1000));
        Step(reference, ran);
        Same(reference);
        // The first call runs the block at 0x0000 and leaves without storing its patch site,
        // since the page at 0x1000 is not in the fetch table before the hart enters a block
        // there. The second runs the block at 0x1000 and the third the one at 0x0000, each
        // leaving once through its patch site, which the next lookup turns into a direct jump;
        // the fourth runs the rest. The page is looked up in the fetch table before every jump
        // into it all the same.
        Assert.That(_cpu.JitBlockCalls, Is.EqualTo(4L), "four calls");
        Assert.That(_cpu.JitExitsPatched, Is.EqualTo(2L), "both JAL exits turned into direct jumps");
        Assert.That(_cpu.JitChains, Is.EqualTo(497L), "jumps from one block into the other, across the page");
        Assert.That(_cpu.JitSteps, Is.EqualTo(1000L));
    }

    [Test]
    public void AJalrToABlockWithCode_GoesOnInTheSameCall()
    {
        // 0x000: ADDI x10, x10, 1; JALR x0, 0x100(x0). 0x100: ADDI x11, x11, 1; JALR x0, 0(x0).
        // JALR is translated only with C, which this hart has.
        uint[] program = new uint[0x100 / 4 + 2];
        program[0] = EncI(0x13, 10, 0, 10, 1);
        program[1] = EncI(0x67, 0, 0, 0, 0x100);
        program[0x100 / 4] = EncI(0x13, 11, 0, 11, 1);
        program[0x100 / 4 + 1] = EncI(0x67, 0, 0, 0, 0);
        Put(program);
        CpuRiscV reference = Reference(program);

        int ran = _cpu.RunAhead(1000);

        Assert.That(ran, Is.EqualTo(1000));
        Step(reference, ran);
        Same(reference);
        Assert.That(_cpu.JitBlockCalls, Is.EqualTo(2L), "two calls, as with JAL");
        Assert.That(_cpu.JitChains, Is.EqualTo(499L), "every JALR but the first goes on in the generated code");
    }

    [Test]
    public void AJumpIntoAPage_PmpNoLongerLetsRun_TrapsAsWithoutTheJit()
    {
        // S-mode code in two pages jumping into each other, then a PMP write takes execute away
        // from the second page. The jump into it must not go on in generated code: the hart
        // fetches there and takes an instruction access fault.
        CpuRiscV hart = TwoAddressSpaceHart(out byte[] ram);
        const uint SecondVa = 0x5000;
        const uint SecondCode = 0xE000;
        PutAt(ram, SpaceACode, new[] { Nop, EncI(0x13, 10, 0, 10, 1), EncJ(0x6F, 0, (int)(SecondVa - (CodeVa + 8))) });
        PutAt(ram, SecondCode, new[] { EncI(0x13, 11, 0, 11, 1), EncJ(0x6F, 0, (int)(CodeVa + 4) - (int)(SecondVa + 4)) });
        BinaryPrimitives.WriteUInt64LittleEndian(ram.AsSpan((int)(SpaceARoot + 0x2000 + (SecondVa >> 12) * 8)), ((ulong)SecondCode >> 12 << 10) | 0x4Bul);
        hart.State.Csrs.Write(CSRFile.SATP, (8ul << 60) | (SpaceARoot >> 12));
        hart.State.PC = CodeVa;
        int done = 0;
        while (done < 400) done += hart.RunAhead(400 - done);
        Assert.That(hart.JitChains, Is.GreaterThan(100L), "the two pages go on into each other");

        // Entry 0: the second code page, read only; entry 1: everything, as before.
        CSRFile csrs = hart.State.Csrs;
        csrs.Write(CSRFile.PMPADDR0, (SecondCode >> 2) | 0x1FFul);
        csrs.Write(CSRFile.PMPADDR0 + 1, 0x003F_FFFF_FFFF_FFFFul);
        csrs.Write(CSRFile.PMPCFG0, (ulong)(CSRFile.PMP_A_NAPOT | CSRFile.PMP_R) | (ulong)(CSRFile.PMP_A_NAPOT | CSRFile.PMP_R | CSRFile.PMP_W | CSRFile.PMP_X) << 8);
        ulong x11 = hart.State.X11;
        // From the first page's block, which then jumps into the second page.
        hart.State.PC = CodeVa + 4;
        for (int i = 0; i < 20 && hart.State.PrivMode == CpuStateRiscV.PRIV_S; i++) hart.RunAhead(100);

        Assert.That(hart.State.PrivMode, Is.EqualTo(CpuStateRiscV.PRIV_M), "the fetch trapped");
        Assert.That(csrs.Mcause, Is.EqualTo(1ul), "instruction access fault");
        Assert.That(csrs.Mtval, Is.EqualTo((ulong)SecondVa));
        Assert.That(hart.State.X11, Is.EqualTo(x11), "nothing in the second page ran after the PMP write");
    }

    [Test]
    public void AfterAReset_AFenceStillEmptiesTheJitTables_SoAPageNoLongerExecutable_Traps()
    {
        // A machine turns the JIT on and then resets the hart (loading a program does). The reset
        // makes a new CSR file; the JIT's tables must still be emptied by SFENCE.VMA. Two S-mode
        // code pages jump into each other; then the second page's PTE loses X, and an SFENCE.VMA
        // runs. The jump into the second page must take an instruction page fault.
        CpuRiscV hart = TwoAddressSpaceHart(out byte[] ram);
        hart.Reset();
        CSRFile csrs = hart.State.Csrs;
        csrs.Write(CSRFile.PMPADDR0, 0x003F_FFFF_FFFF_FFFFul);
        csrs.Write(CSRFile.PMPCFG0, (ulong)(CSRFile.PMP_A_NAPOT | CSRFile.PMP_R | CSRFile.PMP_W | CSRFile.PMP_X));
        hart.State.PrivMode = CpuStateRiscV.PRIV_S;
        const uint SecondVa = 0x5000;
        const uint SecondCode = 0xE000;
        PutAt(ram, SpaceACode, new[] { Nop, EncI(0x13, 10, 0, 10, 1), EncJ(0x6F, 0, (int)(SecondVa - (CodeVa + 8))) });
        PutAt(ram, SecondCode, new[] { EncI(0x13, 11, 0, 11, 1), EncJ(0x6F, 0, (int)(CodeVa + 4) - (int)(SecondVa + 4)) });
        int pte = (int)(SpaceARoot + 0x2000 + (SecondVa >> 12) * 8);
        BinaryPrimitives.WriteUInt64LittleEndian(ram.AsSpan(pte), ((ulong)SecondCode >> 12 << 10) | 0x4Bul);
        csrs.Write(CSRFile.SATP, (8ul << 60) | (SpaceARoot >> 12));
        hart.State.PC = CodeVa;
        int done = 0;
        while (done < 400) done += hart.RunAhead(400 - done);
        Assert.That(hart.JitChains, Is.GreaterThan(100L), "the two pages go on into each other");

        // The second page: V R A, no X. Then SFENCE.VMA x0, x0 at CodeVa, in place of the NOP.
        BinaryPrimitives.WriteUInt64LittleEndian(ram.AsSpan(pte), ((ulong)SecondCode >> 12 << 10) | 0x43ul);
        PutAt(ram, SpaceACode, new[] { 0x1200_0073u });
        ulong x11 = hart.State.X11;
        hart.State.PC = CodeVa;
        for (int i = 0; i < 20 && hart.State.PrivMode == CpuStateRiscV.PRIV_S; i++) hart.RunAhead(100);

        Assert.That(hart.State.PrivMode, Is.EqualTo(CpuStateRiscV.PRIV_M), "the fetch trapped");
        Assert.That(csrs.Mcause, Is.EqualTo(12ul), "instruction page fault");
        Assert.That(csrs.Mtval, Is.EqualTo((ulong)SecondVa));
        Assert.That(hart.State.X11, Is.EqualTo(x11), "nothing in the second page ran after the fence");
    }

    // An AMO at 0x800 with x11 = 0x800 and x12 = rs2, rd = x10. The word forms read and write the
    // low word only, use the low word of rs2 (its high half here is not zero) and sign-extend the
    // old word into rd; min/max compare signed, minu/maxu unsigned (Vol I, "Atomic Memory
    // Operations"). Memory holds -2 (all ones but bit 0), rs2 is 5.
    [TestCase(0x00u, false, 3ul, TestName = "AMOADD.W")]
    [TestCase(0x01u, false, 5ul, TestName = "AMOSWAP.W")]
    [TestCase(0x04u, false, 0xFFFF_FFFBul, TestName = "AMOXOR.W")]
    [TestCase(0x08u, false, 0xFFFF_FFFFul, TestName = "AMOOR.W")]
    [TestCase(0x0Cu, false, 4ul, TestName = "AMOAND.W")]
    [TestCase(0x10u, false, 0xFFFF_FFFEul, TestName = "AMOMIN.W keeps -2")]
    [TestCase(0x14u, false, 5ul, TestName = "AMOMAX.W takes 5")]
    [TestCase(0x18u, false, 5ul, TestName = "AMOMINU.W takes 5")]
    [TestCase(0x1Cu, false, 0xFFFF_FFFEul, TestName = "AMOMAXU.W keeps 0xFFFFFFFE")]
    [TestCase(0x00u, true, 3ul, TestName = "AMOADD.D")]
    [TestCase(0x01u, true, 5ul, TestName = "AMOSWAP.D")]
    [TestCase(0x04u, true, 0xFFFF_FFFF_FFFF_FFFBul, TestName = "AMOXOR.D")]
    [TestCase(0x08u, true, 0xFFFF_FFFF_FFFF_FFFFul, TestName = "AMOOR.D")]
    [TestCase(0x0Cu, true, 4ul, TestName = "AMOAND.D")]
    [TestCase(0x10u, true, 0xFFFF_FFFF_FFFF_FFFEul, TestName = "AMOMIN.D keeps -2")]
    [TestCase(0x14u, true, 5ul, TestName = "AMOMAX.D takes 5")]
    [TestCase(0x18u, true, 5ul, TestName = "AMOMINU.D takes 5")]
    [TestCase(0x1Cu, true, 0xFFFF_FFFF_FFFF_FFFEul, TestName = "AMOMAXU.D keeps all ones but bit 0")]
    public void AnAmo_InTheBlock_GivesTheSpecValues(uint funct5, bool doubleword, ulong memoryAfter)
    {
        for (int i = 0; i < 8; i++) _ram[0x800 + i] = 0xFF;
        _ram[0x800] = 0xFE;
        ulong rs2 = doubleword ? 5ul : 0x1234_5678_0000_0005ul;
        uint word = EncR(0x2F, 10, doubleword ? 3u : 2u, 11, 12, funct5 << 2);

        RunAtomics(new[] { word }, 0x800, rs2, 0);

        ulong memory = BinaryPrimitives.ReadUInt64LittleEndian(_ram.AsSpan(0x800));
        Assert.That(memory, Is.EqualTo(doubleword ? memoryAfter : 0xFFFF_FFFF_0000_0000ul | memoryAfter), "memory: the word forms leave the high word alone");
        Assert.That(_cpu.State.X10, Is.EqualTo(0xFFFF_FFFF_FFFF_FFFEul), "rd: the old value, a word sign-extended");
    }

    [Test]
    public void APageTouchedOnlyByAtomics_EntersTheTables_AndTheNextPassRunsInTheBlock()
    {
        // AMOADD.W x10, x12, (x11) at 0x2000 and LR.D x13, (x14) at 0x3000, pages no plain load
        // or store touches. The hart makes them the first time; the second pass runs in the block.
        uint[] program = { EncR(0x2F, 10, 2, 11, 12, 0), EncR(0x2F, 13, 3, 14, 0, 0x02u << 2), EncJ(0x6F, 0, 0) };
        Put(program);
        CpuRiscV reference = Reference(program);
        CpuRiscV[] harts = { _cpu, reference };
        for (int h = 0; h < 2; h++)
        {
            harts[h].State.X11 = 0x2000;
            harts[h].State.X12 = 1;
            harts[h].State.X14 = 0x3000;
        }
        int done = 0;
        while (done < 3) done += _cpu.RunAhead(3 - done);
        Step(reference, done);
        _cpu.State.PC = 0;
        reference.State.PC = 0;
        long before = _cpu.JitSteps;

        int ran = _cpu.RunAhead(3);

        Assert.That(ran, Is.EqualTo(3));
        Assert.That(_cpu.JitSteps - before, Is.EqualTo(3L), "both atomics ran as generated code");
        Step(reference, 3);
        Same(reference);
        SameRam(reference);
        Assert.That(BinaryPrimitives.ReadUInt32LittleEndian(_ram.AsSpan(0x2000)), Is.EqualTo(2u), "two AMOADDs of 1");
    }

    [TestCase(0xF8F427AFu, TestName = "funct5 11111, reserved")]
    [TestCase(0x28F427AFu, TestName = "funct5 00101 (AMOCAS, which this hart does not have)")]
    [TestCase(0x10C427AFu, TestName = "LR.W with rs2 not 0")]
    public void AReservedAtomicEncoding_IsNotTranslated_AndTrapsAsIllegal(uint word)
    {
        // ADDI x10, x10, 1, then the encoding: the block holds the ADDI and leaves before it.
        uint[] program = { EncI(0x13, 10, 0, 10, 1), word, EncJ(0x6F, 0, 0) };
        Put(program);
        CpuRiscV reference = Reference(program);
        int done = 0;
        while (done < 2) done += _cpu.RunAhead(2 - done);
        Step(reference, done);

        Assert.That(_cpu.State.Csrs.Mcause, Is.EqualTo(2ul), "illegal instruction");
        Assert.That(_cpu.State.Csrs.Mtval, Is.EqualTo((ulong)word), "the instruction bits");
        Same(reference);
    }

    [Test]
    public void LrThenSc_InTheBlock_Stores_AndScGivesZero_AndDropsTheReservation()
    {
        BinaryPrimitives.WriteUInt64LittleEndian(_ram.AsSpan(0x800), 0x1111_2222_3333_4444ul);
        // LR.D x13, (x11); SC.D x10, x12, (x11)
        RunAtomics(new[] { EncR(0x2F, 13, 3, 11, 0, 0x02u << 2), EncR(0x2F, 10, 3, 11, 12, 0x03u << 2) }, 0x800, 0x5555_6666_7777_8888ul, 0);

        Assert.That(_cpu.State.X13, Is.EqualTo(0x1111_2222_3333_4444ul), "LR read the doubleword");
        Assert.That(_cpu.State.X10, Is.EqualTo(0ul), "SC succeeded");
        Assert.That(BinaryPrimitives.ReadUInt64LittleEndian(_ram.AsSpan(0x800)), Is.EqualTo(0x5555_6666_7777_8888ul));
        Assert.That(_cpu.State.ReservationSize, Is.EqualTo((byte)0), "SC always drops the reservation");
    }

    [Test]
    public void ScWithNoReservation_InTheBlock_StoresNothing_AndGivesOne()
    {
        BinaryPrimitives.WriteUInt64LittleEndian(_ram.AsSpan(0x800), 0x1111_2222_3333_4444ul);
        // SC.D x10, x12, (x11) with no LR before it.
        RunAtomics(new[] { EncR(0x2F, 10, 3, 11, 12, 0x03u << 2) }, 0x800, 0x5555_6666_7777_8888ul, 0);

        Assert.That(_cpu.State.X10, Is.EqualTo(1ul), "SC failed");
        Assert.That(BinaryPrimitives.ReadUInt64LittleEndian(_ram.AsSpan(0x800)), Is.EqualTo(0x1111_2222_3333_4444ul), "nothing stored");
    }

    [Test]
    public void ScOutsideTheReservation_InTheBlock_Fails()
    {
        // LR.W x13, (x11) reserves 0x800-0x803; SC.W x10, x12, (x14) at 0x804 is outside it.
        RunAtomics(new[] { EncR(0x2F, 13, 2, 11, 0, 0x02u << 2), EncR(0x2F, 10, 2, 14, 12, 0x03u << 2) }, 0x800, 7ul, 0x804);

        Assert.That(_cpu.State.X10, Is.EqualTo(1ul), "SC failed");
        Assert.That(_ram[0x804], Is.EqualTo((byte)0), "nothing stored");
    }

    [Test]
    public void AnLrInTheBlock_MakesTheReservationTheHartsScSees()
    {
        BinaryPrimitives.WriteUInt64LittleEndian(_ram.AsSpan(0x800), 0x1111_2222_3333_4444ul);
        // LR.D x13, (x11) in generated code, then SC.D x10, x12, (x11) made by the hart.
        RunAtomics(new[] { EncR(0x2F, 13, 3, 11, 0, 0x02u << 2) }, 0x800, 0x5555_6666_7777_8888ul, 0);
        WriteWord(_ram, 0x100, EncR(0x2F, 10, 3, 11, 12, 0x03u << 2));
        _cpu.State.PC = 0x100;
        _cpu.ExecuteOne();

        Assert.That(_cpu.State.X10, Is.EqualTo(0ul), "the hart's SC found the reservation");
        Assert.That(BinaryPrimitives.ReadUInt64LittleEndian(_ram.AsSpan(0x800)), Is.EqualTo(0x5555_6666_7777_8888ul));
    }

    [Test]
    public void AMisalignedAmo_LeavesTheBlock_AndTheHartRaisesAddressMisaligned()
    {
        // SB x0, 0x600(x0) puts the page in the store table; AMOADD.W x10, x12, (x11), first at
        // 0x800 (made by the hart, no trap, so the mode stays as it is), then at 0x802.
        uint[] program = { EncS(0x23, 0, 0, 0, 0x600), EncR(0x2F, 10, 2, 11, 12, 0), EncJ(0x6F, 0, 0) };
        Put(program);
        CpuRiscV reference = Reference(program);
        _cpu.State.X11 = 0x800;
        reference.State.X11 = 0x800;
        int done = 0;
        while (done < 2) done += _cpu.RunAhead(2 - done);
        Step(reference, done);
        // Again from the start, the page now in the table, mcause cleared, the address misaligned.
        _cpu.State.PC = 0;
        reference.State.PC = 0;
        _cpu.State.X11 = 0x802;
        reference.State.X11 = 0x802;
        _cpu.State.Csrs.Write(CSRFile.MCAUSE, 0);
        reference.State.Csrs.Write(CSRFile.MCAUSE, 0);
        long before = _cpu.JitSteps;
        int ran = _cpu.RunAhead(10);
        Assert.That(ran, Is.EqualTo(1), "the block left before the AMO");
        ran += _cpu.RunAhead(1);
        Step(reference, ran);

        Assert.That(_cpu.JitSteps - before, Is.EqualTo(1L), "the SB ran in the block, the AMO did not");
        Assert.That(_cpu.State.Csrs.Mcause, Is.EqualTo(6ul), "store/AMO address misaligned");
        Assert.That(_cpu.State.Csrs.Mtval, Is.EqualTo(0x802ul));
        Same(reference);
    }

    [Test]
    public void EveryBudget_OfTwoBlocksGoingOnIntoEachOther_StopsExactlyWhereSingleStepsDo()
    {
        uint[] program = TwoBlockProgram(0x100);
        for (int budget = 2; budget < 40; budget++)
        {
            _cpu = NewHart(out _ram);
            _cpu.Use(new CpuOptions { Jit = CpuJit.On });
            _cpu.JitThreshold = 1;
            Put(program);
            CpuRiscV reference = Reference(program);
            int done = 0;
            while (done < 200) done += _cpu.RunAhead(budget);

            Step(reference, done);
            Same(reference, "budget " + budget);
            Assert.That(_cpu.JitChains, Is.GreaterThan(0L), "budget " + budget + ": blocks went on into each other");
        }
    }

    [Test]
    public void ChangedCode_InTheBlockJumpedInto_IsSeen_AndThatBlockIsMadeAgain()
    {
        uint[] program = TwoBlockProgram(0x100);
        Put(program);
        CpuRiscV reference = Reference(program);
        // 100 instructions: 50 runs of each block, and PC back at 0x000, so the next call enters
        // the unchanged block and the changed one is reached only by a jump from it.
        int done = _cpu.RunAhead(101);
        Assert.That(done, Is.EqualTo(100));
        Assert.That(_cpu.State.PC, Is.EqualTo(0ul));
        Step(reference, done);
        long made = _cpu.JitBlocksMade;
        // Both JAL exits are direct jumps by now, so the changed block is reached through a jump
        // straight to its old code, whose chain entry finds the bytes changed and leaves.
        Assert.That(_cpu.JitExitsPatched, Is.EqualTo(2L), "both exits patched before the change");

        // 0x100 ADDI x11, x11, 1 becomes ADDI x11, x11, 7 in both RAMs.
        uint changed = EncI(0x13, 11, 0, 11, 7);
        WriteWord(_ram, 0x100, changed);
        WriteWord(_referenceRam, 0x100, changed);

        int ran = _cpu.RunAhead(1000);
        Step(reference, ran);

        Same(reference);
        Assert.That(_cpu.JitBlocksMade, Is.EqualTo(made + 1), "the changed block was made again");
    }

    [Test]
    public void WhileTheDebuggerHasTheHartStopped_NoBlockGoesOnIntoAnother()
    {
        uint[] program = TwoBlockProgram(0x100);
        Put(program);
        CpuRiscV reference = Reference(program);
        int done = _cpu.RunAhead(100);
        Step(reference, done);
        long chains = _cpu.JitChains;

        _cpu.EnterStopMode(RetroCore.CPU.Base.StopMode.PAUSED, "test");
        int ran = _cpu.RunAhead(100);
        Assert.That(ran, Is.EqualTo(2), "the block at PC ran, and nothing after it");
        Assert.That(_cpu.JitChains, Is.EqualTo(chains), "no jump into the other block");
        Step(reference, ran);

        _cpu.ClearStopMode();
        ran = _cpu.RunAhead(100);
        Assert.That(ran, Is.EqualTo(100));
        Assert.That(_cpu.JitChains, Is.GreaterThan(chains), "jumps again once the stop is cleared");
        Step(reference, ran);
        Same(reference);
    }

    [Test]
    public void Counters_CountEveryInstructionTheBlockRan()
    {
        uint[] program = MixedProgram();
        Put(program);
        CpuRiscV reference = Reference(program);
        int ran = _cpu.RunAhead(40);
        Step(reference, ran);
        Assert.That(_cpu.State.Csrs.Minstret, Is.EqualTo(reference.State.Csrs.Minstret), "minstret");
        Assert.That(_cpu.State.Csrs.Mcycle, Is.EqualTo(reference.State.Csrs.Mcycle), "mcycle");
        Assert.That(_cpu.State.TotalInstructionsExecuted, Is.EqualTo(reference.State.TotalInstructionsExecuted), "the state's count");
        Assert.That(_cpu.TotalInstructionsExecuted, Is.EqualTo(reference.TotalInstructionsExecuted), "the hart's count");
        Assert.That(_cpu.TotalCycles, Is.EqualTo(reference.TotalCycles), "cycles");
    }

    [Test]
    public void AnRv32Hart_IsTranslated_AndRunsItsLoopAsGeneratedCode()
    {
        // ADDI x10, x10, 1; JAL x0, -4: five passes of two in a budget of 10. The RV32 results
        // are tested in CpuRiscVJitRv32Tests.
        MachineBus bus = new MachineBus();
        byte[] ram = new byte[0x1_0000];
        bus.InstallFastMemory(0, (uint)ram.Length - 1, ram, false, "RAM");
        CpuRiscV rv32 = new CpuRiscV(bus, CpuLevel.RV32GC);
        rv32.Reset();
        rv32.DirectRam = bus.OpenDirectWindow(0);
        rv32.Use(new CpuOptions { Jit = CpuJit.On });
        rv32.JitThreshold = 1;
        WriteWords(ram, new[] { EncI(0x13, 10, 0, 10, 1), EncJ(0x6F, 0, -4) });
        int ran = rv32.RunAhead(10);
        Assert.That(ran, Is.EqualTo(10), "the whole budget ran");
        Assert.That(rv32.JitSteps, Is.EqualTo(10L), "all of it as generated code");
        Assert.That(rv32.State.X10, Is.EqualTo(5ul), "five passes");
    }

    // Every kind the translator writes, with jumps inside the block both ways. The NOPs from 0x40
    // to 0xFC are walked too, so 0x100 and 0x104 are in the same block and the whole program is
    // one block that loops for ever; the zero word at 0x108 (illegal) ends the walk:
    //   0x00 ADDI x5, x0, 3          0x04 ADDI x6, x0, -7
    //   0x08 MUL  x7, x5, x6         0x0C DIV  x8, x7, x5       0x10 REMU x9, x7, x5
    //   0x14 ADDW x10, x7, x9        0x18 SLLI x11, x10, 3      0x1C SRAI x12, x11, 2
    //   0x20 ADDI x5, x5, -1         0x24 BNE  x5, x0, -0x1C (to 0x08)
    //   0x28 XOR  x13, x12, x8       0x2C BGEU x13, x0, +8 (to 0x34, always)
    //   0x30 ADDI x14, x0, 99 (jumped over)
    //   0x34 SLTU x15, x6, x5        0x38 AUIPC x16, 0          0x3C JAL x1, +0xC4 (to 0x100)
    //   0x100 ADDI x17, x17, 1       0x104 JAL x0, -0x104 (to 0x000)
    private static uint[] MixedProgram()
    {
        uint[] program = new uint[0x108 / 4];
        for (int i = 0; i < program.Length; i++) program[i] = EncI(0x13, 0, 0, 0, 0);
        program[0x00 / 4] = EncI(0x13, 5, 0, 0, 3);
        program[0x04 / 4] = EncI(0x13, 6, 0, 0, -7);
        program[0x08 / 4] = EncR(0x33, 7, 0, 5, 6, 1);
        program[0x0C / 4] = EncR(0x33, 8, 4, 7, 5, 1);
        program[0x10 / 4] = EncR(0x33, 9, 7, 7, 5, 1);
        program[0x14 / 4] = EncR(0x3B, 10, 0, 7, 9, 0);
        program[0x18 / 4] = EncI(0x13, 11, 1, 10, 3);
        program[0x1C / 4] = EncI(0x13, 12, 5, 11, 0x400 | 2);
        program[0x20 / 4] = EncI(0x13, 5, 0, 5, -1);
        program[0x24 / 4] = EncB(0x63, 1, 5, 0, 0x08 - 0x24);
        program[0x28 / 4] = EncR(0x33, 13, 4, 12, 8, 0);
        program[0x2C / 4] = EncB(0x63, 7, 13, 0, 8);
        program[0x30 / 4] = EncI(0x13, 14, 0, 0, 99);
        program[0x34 / 4] = EncR(0x33, 15, 3, 6, 5, 0);
        program[0x38 / 4] = EncU(0x17, 16, 0);
        program[0x3C / 4] = EncJ(0x6F, 1, 0x100 - 0x3C);
        program[0x100 / 4] = EncI(0x13, 17, 0, 17, 1);
        program[0x104 / 4] = EncJ(0x6F, 0, -0x104);
        return program;
    }

    // A loop of loads and stores on data at 0x3FE to 0x453, in the same page as the code (which
    // ends at 0x40, so no store reaches it), and one load at 0xFFE to 0x1001. That LW runs into
    // the next page, so it leaves the block in the middle of a segment on every pass, and the
    // count taken back at a miss is checked all the time. x12 must be 0x800 at the start
    // (MemoryProgramX12):
    //   0x00 ADDI x5, x0, 0x400      0x04 ADDI x6, x0, 10
    //   0x08 SD   x6, 0(x5)          0x0C LD   x7, 0(x5)        0x10 ADD x8, x8, x7
    //   0x14 SW   x8, 8(x5)          0x18 LBU  x9, 8(x5)        0x1C ADD x8, x8, x9
    //   0x20 SH   x9, -2(x5)         0x24 LW   x11, 0x7FE(x12) (into the next page)    0x28 ADD x8, x8, x11
    //   0x2C ADDI x5, x5, 8          0x30 ADDI x6, x6, -1       0x34 BNE x6, x0, -0x2C (to 0x08)
    //   0x38 LH   x10, 0x400(x0)     0x3C JAL  x0, -0x3C (to 0x00)
    private static uint[] MemoryProgram()
    {
        return new[]
        {
            EncI(0x13, 5, 0, 0, 0x400), EncI(0x13, 6, 0, 0, 10),
            EncS(0x23, 3, 5, 6, 0), EncI(0x03, 7, 3, 5, 0), EncR(0x33, 8, 0, 8, 7, 0),
            EncS(0x23, 2, 5, 8, 8), EncI(0x03, 9, 4, 5, 8), EncR(0x33, 8, 0, 8, 9, 0),
            EncS(0x23, 1, 5, 9, -2), EncI(0x03, 11, 2, 12, 0x7FE), EncR(0x33, 8, 0, 8, 11, 0),
            EncI(0x13, 5, 0, 5, 8), EncI(0x13, 6, 0, 6, -1), EncB(0x63, 1, 6, 0, 0x08 - 0x34),
            EncI(0x03, 10, 1, 0, 0x400), EncJ(0x6F, 0, -0x3C),
        };
    }

    // Runs one load or store followed by JAL x0, 0 twice from the same start: the first pass
    // leaves the block at the access (its page is not in the table yet) and the hart makes it;
    // the second runs both instructions in the block. A reference hart with the JIT off does the
    // same, and they must agree on the registers, the counts and the RAM.
    private void RunMemory(uint word, ulong x11, ulong x12)
    {
        uint[] program = { word, EncJ(0x6F, 0, 0) };
        Put(program);
        byte[] start = (byte[])_ram.Clone();
        CpuRiscV reference = Reference(program);
        Array.Copy(start, _referenceRam, start.Length);
        _cpu.State.X11 = x11;
        _cpu.State.X12 = x12;
        reference.State.X11 = x11;
        reference.State.X12 = x12;

        int first = _cpu.RunAhead(2);
        Step(reference, first);

        // Back to the start, RAM and rd included, on both.
        _cpu.State.PC = 0;
        _cpu.State.X10 = 0;
        reference.State.PC = 0;
        reference.State.X10 = 0;
        Array.Copy(start, _ram, start.Length);
        Array.Copy(start, _referenceRam, start.Length);
        long before = _cpu.JitSteps;

        int ran = _cpu.RunAhead(2);

        Assert.That(ran, Is.EqualTo(2));
        Assert.That(_cpu.JitSteps - before, Is.EqualTo(2L), "both ran as generated code");
        Step(reference, 2);
        Same(reference);
        SameRam(reference);
    }

    // Runs SB x0, 0x600(x0) and LD x15, 0x600(x0), which put page 0 in the store and load tables
    // (an atomic made by the hart goes through the bus and fills no table), then the atomics,
    // then JAL x0, 0: once made by the hart, then again from the same start (RAM, rd, x13 and the
    // reservation put back) as one call of generated code, checked against single steps.
    private void RunAtomics(uint[] atomics, ulong x11, ulong x12, ulong x14)
    {
        uint[] program = new uint[atomics.Length + 3];
        program[0] = EncS(0x23, 0, 0, 0, 0x600);
        program[1] = EncI(0x03, 15, 3, 0, 0x600);
        Array.Copy(atomics, 0, program, 2, atomics.Length);
        program[program.Length - 1] = EncJ(0x6F, 0, 0);
        int n = program.Length;
        Put(program);
        byte[] start = (byte[])_ram.Clone();
        CpuRiscV reference = Reference(program);
        Array.Copy(start, _referenceRam, start.Length);
        CpuRiscV[] harts = { _cpu, reference };
        for (int h = 0; h < 2; h++)
        {
            harts[h].State.X11 = x11;
            harts[h].State.X12 = x12;
            harts[h].State.X14 = x14;
        }
        int done = 0;
        while (done < n) done += _cpu.RunAhead(n - done);
        Step(reference, done);

        for (int h = 0; h < 2; h++)
        {
            harts[h].State.PC = 0;
            harts[h].State.X10 = 0;
            harts[h].State.X13 = 0;
            harts[h].State.ReservationSize = 0;
        }
        Array.Copy(start, _ram, start.Length);
        Array.Copy(start, _referenceRam, start.Length);
        long before = _cpu.JitSteps;

        int ran = _cpu.RunAhead(n);

        Assert.That(ran, Is.EqualTo(n));
        Assert.That(_cpu.JitSteps - before, Is.EqualTo((long)n), "every instruction ran as generated code");
        Step(reference, n);
        Same(reference);
        SameRam(reference);
        Assert.That(_cpu.State.ReservationSize, Is.EqualTo(reference.State.ReservationSize), "reservation size");
        Assert.That(_cpu.State.ReservationAddress, Is.EqualTo(reference.State.ReservationAddress), "reservation address");
    }

    // Every RAM byte is the reference's (the reference made last by Reference).
    private void SameRam(CpuRiscV reference, string where = "")
    {
        for (int i = 0; i < _ram.Length; i++)
        {
            if (_ram[i] != _referenceRam[i]) Assert.Fail($"{where} RAM at 0x{i:X}: 0x{_ram[i]:X2} against the reference's 0x{_referenceRam[i]:X2}");
        }
    }

    // The reference's RAM becomes a copy of this hart's.
    private void CopyRam(CpuRiscV reference) => Array.Copy(_ram, _referenceRam, _ram.Length);

    // Runs one instruction followed by JAL x0, 0 as a block of budget 2, and checks rd = x10.
    private void RunOne(uint word, ulong rs1, ulong rs2, ulong expected)
    {
        Put(new[] { word, EncJ(0x6F, 0, 0) });
        _cpu.State.X11 = rs1;
        _cpu.State.X12 = rs2;
        CpuRiscV reference = Reference(new[] { word, EncJ(0x6F, 0, 0) });
        reference.State.X11 = rs1;
        reference.State.X12 = rs2;

        int ran = _cpu.RunAhead(2);

        Assert.That(ran, Is.EqualTo(2));
        Assert.That(_cpu.JitSteps, Is.EqualTo(2L), "both ran as generated code");
        Assert.That(_cpu.State.X10, Is.EqualTo(expected), $"rd: 0x{_cpu.State.X10:X} against the spec's 0x{expected:X}");
        Step(reference, 2);
        Same(reference);
    }

    [Test]
    public void TheSameCode_AtOneVirtualPc_InTwoAddressSpaces_IsOneBlock()
    {
        // Two processes run the same code from their own physical pages at virtual 0x4000, as
        // every Linux process runs the kernel's code: the block made under one satp is the one the
        // other uses.
        CpuRiscV hart = TwoAddressSpaceHart(out byte[] ram);
        uint[] code = { Nop, EncI(0x13, 10, 0, 10, 1), EncI(0x13, 11, 0, 11, 2), EncJ(0x6F, 0, 0) };
        PutAt(ram, SpaceACode, code);
        PutAt(ram, SpaceBCode, code);

        Assert.That(RunIn(hart, SpaceARoot), Is.EqualTo(9L), "all but the first step ran as generated code");
        Assert.That(hart.JitBlocksMade, Is.EqualTo(1L), "the block is made under the first satp");
        Assert.That(hart.State.X10, Is.EqualTo(1ul));
        Assert.That(hart.State.X11, Is.EqualTo(2ul));

        Assert.That(RunIn(hart, SpaceBRoot), Is.EqualTo(9L));
        Assert.That(hart.JitBlocksMade, Is.EqualTo(1L), "the second satp finds the block made under the first");
        Assert.That(hart.State.X10, Is.EqualTo(1ul));
        Assert.That(hart.State.X11, Is.EqualTo(2ul));
    }

    [Test]
    public void OtherCode_AtOneVirtualPc_InAnotherAddressSpace_RunsAsItsOwn()
    {
        // The two processes map different code at virtual 0x4000. Each runs its own: the bytes at
        // the PC's page under the satp of the moment pick the block. Both blocks stay in the PC's
        // set, so going back to the first address space makes nothing again (with one block per
        // slot it was made a third time, which over a Linux desktop boot made 20,000 to 30,000
        // blocks per billion instructions).
        CpuRiscV hart = TwoAddressSpaceHart(out byte[] ram);
        PutAt(ram, SpaceACode, new[] { Nop, EncI(0x13, 10, 0, 10, 1), EncI(0x13, 11, 0, 11, 2), EncJ(0x6F, 0, 0) });
        PutAt(ram, SpaceBCode, new[] { Nop, EncI(0x13, 10, 0, 10, 5), EncI(0x13, 11, 0, 11, 7), EncJ(0x6F, 0, 0) });

        Assert.That(RunIn(hart, SpaceARoot), Is.EqualTo(9L), "all but the first step ran as generated code");
        Assert.That(hart.State.X10, Is.EqualTo(1ul));
        Assert.That(hart.State.X11, Is.EqualTo(2ul));

        Assert.That(RunIn(hart, SpaceBRoot), Is.EqualTo(9L));
        Assert.That(hart.State.X10, Is.EqualTo(5ul), "the second address space ran its own code");
        Assert.That(hart.State.X11, Is.EqualTo(7ul));
        Assert.That(hart.JitBlocksMade, Is.EqualTo(2L));

        Assert.That(RunIn(hart, SpaceARoot), Is.EqualTo(9L));
        Assert.That(hart.State.X10, Is.EqualTo(1ul), "and the first its own again");
        Assert.That(hart.State.X11, Is.EqualTo(2ul));
        Assert.That(hart.JitBlocksMade, Is.EqualTo(2L), "the first address space's block was kept");
    }

    [Test]
    public void ALoadsPage_KnownInOneMode_IsStillKnown_AfterAnotherModeRan()
    {
        // A block in S-mode loads from a data page. Once the hart has made that load itself, the
        // block's load finds the page in the table of its mode. Running in another mode (SUM set:
        // other blocks and their own tables) and coming back must not lose it: the block then runs
        // all ten steps as generated code, the load included.
        CpuRiscV hart = TwoAddressSpaceHart(out byte[] ram);
        PutAt(ram, SpaceACode, new[] { Nop, EncI(0x03, 12, 3, 13, 0), EncI(0x13, 10, 0, 10, 1), EncJ(0x6F, 0, 0) });
        BinaryPrimitives.WriteUInt64LittleEndian(ram.AsSpan((int)(SpaceARoot + 0x2000 + (DataVa >> 12) * 8)), ((ulong)DataPage >> 12 << 10) | 0xC7ul);
        BinaryPrimitives.WriteUInt64LittleEndian(ram.AsSpan((int)DataPage), 0x1234_5678_9ABC_DEF0ul);
        hart.State.Csrs.Write(CSRFile.SATP, (8ul << 60) | (SpaceARoot >> 12));
        hart.State.X13 = DataVa;

        RunFrom(hart);                                      // the hart learns both pages
        Assert.That(RunFrom(hart), Is.EqualTo(10L), "the load finds its page");
        Assert.That(hart.State.X12, Is.EqualTo(0x1234_5678_9ABC_DEF0ul));

        hart.State.Csrs.Mstatus |= CSRFile.MSTATUS_SUM;
        Assert.That(RunFrom(hart), Is.LessThan(10L), "with SUM set: a block of its own, whose load misses once");
        hart.State.Csrs.Mstatus &= ~CSRFile.MSTATUS_SUM;

        Assert.That(RunFrom(hart), Is.EqualTo(10L), "back with SUM clear: the page is still known");
        Assert.That(hart.State.X12, Is.EqualTo(0x1234_5678_9ABC_DEF0ul));
        Assert.That(hart.State.X10, Is.EqualTo(1ul));
    }

    [Test]
    public void ALoadsPage_KnownInSupervisorMode_IsNotUsedInUserMode()
    {
        // The data page has no U bit. S-mode loads it, so S-mode's table holds it. A U-mode block
        // loading the same address must not find it there: the load reaches the hart, which takes
        // a load page fault.
        CpuRiscV hart = TwoAddressSpaceHart(out byte[] ram);
        PutAt(ram, SpaceACode, new[] { Nop, EncI(0x03, 12, 3, 13, 0), EncI(0x13, 10, 0, 10, 1), EncJ(0x6F, 0, 0) });
        // The NOP runs as one step while the hart learns the U-mode fetch page; the load then
        // starts a block.
        PutAt(ram, UserCode, new[] { Nop, EncI(0x03, 12, 3, 13, 0), EncJ(0x6F, 0, 0) });
        BinaryPrimitives.WriteUInt64LittleEndian(ram.AsSpan((int)(SpaceARoot + 0x2000 + (DataVa >> 12) * 8)), ((ulong)DataPage >> 12 << 10) | 0xC7ul);
        BinaryPrimitives.WriteUInt64LittleEndian(ram.AsSpan((int)(SpaceARoot + 0x2000 + (UserVa >> 12) * 8)), ((ulong)UserCode >> 12 << 10) | 0x5Bul);
        BinaryPrimitives.WriteUInt64LittleEndian(ram.AsSpan((int)DataPage), 0x1234_5678_9ABC_DEF0ul);
        hart.State.Csrs.Write(CSRFile.SATP, (8ul << 60) | (SpaceARoot >> 12));
        hart.State.X13 = DataVa;
        RunFrom(hart);
        Assert.That(RunFrom(hart), Is.EqualTo(10L), "S-mode's table holds the page");

        long made = hart.JitBlocksMade;
        hart.State.PrivMode = CpuStateRiscV.PRIV_U;
        hart.State.X12 = 0;
        hart.State.PC = UserVa;
        int done = 0;
        for (int i = 0; i < 4 && hart.State.PrivMode == CpuStateRiscV.PRIV_U; i++) done += hart.RunAhead(4);
        Assert.That(hart.JitBlocksMade, Is.GreaterThan(made), "the load was in a block");

        Assert.That(hart.State.PrivMode, Is.EqualTo(CpuStateRiscV.PRIV_M), "the load trapped");
        Assert.That(hart.State.Csrs.Mcause, Is.EqualTo(13ul), "load page fault");
        Assert.That(hart.State.Csrs.Mtval, Is.EqualTo((ulong)DataVa));
        Assert.That(hart.State.X12, Is.EqualTo(0ul), "nothing was loaded");
    }

    // The six CSR instructions on sstatus (CSR 0x100), in M-mode, as generated code: rd (x10, or
    // x11 = rs1), the next PC, mstatus, the counts and every register must be what a hart with the
    // JIT off gives one step at a time (Vol II, "Supervisor Status Register (sstatus)": sstatus is
    // a view of mstatus's SIE, SPIE, SPP, FS, SUM, MXR, UXL and SD fields). The program is the
    // instruction, ADDI x20, x20, 1 and a JAL back, run in budgets of seven.
    // mstatus bits used: SIE 0x2, MIE 0x8, SPIE 0x20, SPP 0x100, MPP 0x1800, FS 0x6000 (Dirty),
    // SUM 0x40000, MXR 0x80000.
    [TestCase(10u, 2u, 0u, 0ul, 0x0000_6022u, TestName = "CSRRS rs1 x0 only reads, SD set as FS is Dirty")]
    [TestCase(10u, 2u, 0u, 0ul, 0x0000_2122u, TestName = "CSRRS rs1 x0, FS Initial: no SD")]
    [TestCase(10u, 2u, 11u, 0x2ul, 0u, TestName = "CSRRS sets SIE")]
    [TestCase(10u, 3u, 11u, 0x2ul, 0x0000_0022u, TestName = "CSRRC clears SIE")]
    [TestCase(10u, 1u, 11u, 0xFFFF_FFFF_FFFF_FFFFul, 0u, TestName = "CSRRW all ones sets only the writable bits")]
    [TestCase(10u, 1u, 0u, 0ul, 0x000C_7922u, TestName = "CSRRW x0 clears the writable bits, keeps MIE and MPP")]
    [TestCase(10u, 1u, 11u, 0x0000_0000_0004_1808ul, 0x0000_6002u, TestName = "CSRRW ignores MIE and MPP in the operand")]
    [TestCase(10u, 5u, 2u, 0ul, 0x0004_0000u, TestName = "CSRRWI 2 sets SIE, clears SUM")]
    [TestCase(10u, 6u, 2u, 0ul, 0u, TestName = "CSRRSI 2 sets SIE")]
    [TestCase(10u, 7u, 2u, 0ul, 0x0000_0022u, TestName = "CSRRCI 2 clears SIE")]
    [TestCase(10u, 6u, 0u, 0ul, 0x0000_6002u, TestName = "CSRRSI 0 only reads")]
    [TestCase(10u, 3u, 11u, 0x6000ul, 0x0000_6002u, TestName = "CSRRC FS turns the FPU off")]
    [TestCase(10u, 2u, 11u, 0x0004_0000ul, 0u, TestName = "CSRRS SUM")]
    [TestCase(10u, 2u, 11u, 0x0008_0000ul, 0u, TestName = "CSRRS MXR")]
    [TestCase(10u, 2u, 11u, 0x0000_0120ul, 0u, TestName = "CSRRS SPIE and SPP")]
    [TestCase(11u, 2u, 11u, 0x0004_0000ul, 0x0000_0002u, TestName = "CSRRS with rd = rs1 sets from the old rs1")]
    [TestCase(0u, 1u, 11u, 0x2ul, 0u, TestName = "CSRRW to x0 writes")]
    public void AnSstatusCsrInstruction_InTheBlock_DoesWhatTheHartDoes(uint rd, uint funct3, uint rs1, ulong x11, uint mstatus)
    {
        uint[] program = { EncI(0x73, rd, funct3, rs1, 0x100), EncI(0x13, 20, 0, 20, 1), EncJ(0x6F, 0, -8) };
        _cpu = StatusHart(out _ram);
        _cpu.Use(new CpuOptions { Jit = CpuJit.On });
        _cpu.JitThreshold = 1;
        Put(program);
        CpuRiscV reference = StatusHart(out byte[] referenceRam);
        WriteWords(referenceRam, program);
        _cpu.State.X11 = x11;
        reference.State.X11 = x11;
        _cpu.State.Csrs.Mstatus |= mstatus;
        reference.State.Csrs.Mstatus |= mstatus;

        int done = 0;
        while (done < 60) done += _cpu.RunAhead(7);
        Step(reference, done);

        Same(reference);
        Assert.That(_cpu.State.Csrs.Mstatus, Is.EqualTo(reference.State.Csrs.Mstatus), "mstatus");
        Assert.That(_cpu.JitSteps, Is.GreaterThan(done / 2), "the instruction ran as generated code");
    }

    [Test]
    public void ACsrInstructionThatChangesSum_LeavesTheBlockRightAfterIt()
    {
        // SUM is part of the mode a block is made for: the next instruction must run in a block of
        // the new mode, so the block leaves after the CSRRS, having run that one instruction.
        _cpu = StatusHart(out _ram);
        _cpu.Use(new CpuOptions { Jit = CpuJit.On });
        _cpu.JitThreshold = 1;
        Put(new[] { EncI(0x73, 0, 2, 11, 0x100), EncI(0x13, 20, 0, 20, 1), EncJ(0x6F, 0, -8) });
        _cpu.State.X11 = CSRFile.MSTATUS_SUM;

        Assert.That(_cpu.RunAhead(100), Is.EqualTo(1), "only the CSRRS ran");
        Assert.That(_cpu.JitSteps, Is.EqualTo(1L), "as generated code");
        Assert.That(_cpu.State.PC, Is.EqualTo(4ul));
        Assert.That(_cpu.State.Csrs.Mstatus & CSRFile.MSTATUS_SUM, Is.EqualTo(CSRFile.MSTATUS_SUM));
    }

    [Test]
    public void ACsrInstructionThatClearsSie_GoesOnInTheBlock()
    {
        // Clearing SIE makes no interrupt takeable and is not part of a block's mode.
        _cpu = StatusHart(out _ram);
        _cpu.Use(new CpuOptions { Jit = CpuJit.On });
        _cpu.JitThreshold = 1;
        Put(new[] { EncI(0x73, 0, 7, 2, 0x100), EncI(0x13, 20, 0, 20, 1), EncJ(0x6F, 0, -8) });
        _cpu.State.Csrs.Mstatus |= CSRFile.MSTATUS_SIE;

        int ran = _cpu.RunAhead(30);
        Assert.That(ran, Is.GreaterThan(3), "went on past the CSRRCI, round the loop");
        Assert.That(_cpu.JitSteps, Is.EqualTo((long)ran), "all as generated code");
        Assert.That(_cpu.State.Csrs.Mstatus & CSRFile.MSTATUS_SIE, Is.EqualTo(0u));
    }

    [Test]
    public void SettingSie_InTheBlock_LetsAPendingSupervisorInterruptIn_RightAfterTheInstruction()
    {
        // S-mode, a supervisor software interrupt pending, enabled in sie and delegated to S, with
        // SIE clear. CSRRSI sstatus, 2 sets SIE: the interrupt is taken before the next
        // instruction (Vol II, "Machine Interrupt Registers": an interrupt is taken when it is
        // pending, enabled, and SIE is set in S-mode), so sepc is that instruction's address and
        // x20 is never incremented. The ADDI before the CSRRSI runs in the same block.
        _cpu = StatusHart(out _ram);
        _cpu.Use(new CpuOptions { Jit = CpuJit.On });
        _cpu.JitThreshold = 1;
        Put(new[] { EncI(0x13, 21, 0, 21, 1), EncI(0x73, 0, 6, 2, 0x100), EncI(0x13, 20, 0, 20, 1), EncJ(0x6F, 0, -4) });
        WriteWord(_ram, 0x800, EncJ(0x6F, 0, 0));
        CSRFile csrs = _cpu.State.Csrs;
        csrs.Write(CSRFile.STVEC, 0x800);
        csrs.Write(CSRFile.MIDELEG, CSRFile.MIP_SSIP);
        csrs.Write(CSRFile.MIE, CSRFile.MIP_SSIP);
        csrs.Write(CSRFile.MIP, CSRFile.MIP_SSIP);
        _cpu.State.PrivMode = CpuStateRiscV.PRIV_S;

        int done = 0;
        for (int i = 0; i < 4 && _cpu.State.PC != 0x800; i++) done += _cpu.RunAhead(20);

        Assert.That(_cpu.State.PC, Is.EqualTo(0x800ul), "the interrupt was taken");
        Assert.That(csrs.Read(CSRFile.SCAUSE), Is.EqualTo((1ul << 63) | 1ul), "supervisor software interrupt");
        Assert.That(csrs.Read(CSRFile.SEPC), Is.EqualTo(8ul), "at the instruction after the CSRRSI");
        Assert.That(_cpu.State.X21, Is.EqualTo(1ul));
        Assert.That(_cpu.State.X20, Is.EqualTo(0ul), "the ADDI after the CSRRSI did not run");
        Assert.That(_cpu.JitSteps, Is.EqualTo(2L), "the ADDI and the CSRRSI ran as generated code");
    }

    // An RV64GC hart with S-mode over 64 KiB of RAM at 0, PMP letting S-mode reach all of it,
    // in M-mode at PC 0, the JIT off.
    private static CpuRiscV StatusHart(out byte[] ram)
    {
        MachineBus bus = new MachineBus();
        ram = new byte[0x1_0000];
        bus.InstallFastMemory(0, (uint)ram.Length - 1, ram, false, "RAM");
        CpuRiscV hart = new CpuRiscV(bus, Xlen.Rv64, CpuLevel.RV64GC.ToExtensions() | IsaExtensions.S);
        hart.Reset();
        hart.DirectRam = bus.OpenDirectWindow(0);
        CSRFile csrs = hart.State.Csrs;
        csrs.Write(CSRFile.PMPADDR0, 0x003F_FFFF_FFFF_FFFFul);
        csrs.Write(CSRFile.PMPCFG0, (ulong)(CSRFile.PMP_A_NAPOT | CSRFile.PMP_R | CSRFile.PMP_W | CSRFile.PMP_X));
        return hart;
    }

    // Ten steps from CodeVa with x10 and x12 cleared and no satp write; returns how many of them
    // generated code ran.
    private static long RunFrom(CpuRiscV hart)
    {
        hart.State.X10 = 0;
        hart.State.X12 = 0;
        hart.State.PC = CodeVa;
        long before = hart.JitSteps;
        int done = 0;
        while (done < 10) done += hart.RunAhead(10 - done);
        Assert.That(done, Is.EqualTo(10));
        return hart.JitSteps - before;
    }

    // A data page in the first address space, for loads (V R W A D).
    private const uint DataVa = 0x5000;
    private const uint DataPage = 0x3000;

    // A user code page in the first address space (V R X U A).
    private const uint UserVa = 0x6000;
    private const uint UserCode = 0xE000;

    // Two Sv39 address spaces over 64 KiB of RAM, each mapping virtual page 0x4000 (V R X A) to
    // its own physical code page: root, level-1 and level-0 tables at 0x8000/0x9000/0xA000 for the
    // first, 0xB000/0xC000/0xD000 for the second. PMP lets S-mode reach everything.
    private const uint CodeVa = 0x4000;
    private static readonly uint Nop = EncI(0x13, 0, 0, 0, 0);
    private const uint SpaceACode = 0x1000;
    private const uint SpaceBCode = 0x2000;
    private const uint SpaceARoot = 0x8000;
    private const uint SpaceBRoot = 0xB000;

    private static CpuRiscV TwoAddressSpaceHart(out byte[] ram)
    {
        MachineBus bus = new MachineBus();
        ram = new byte[0x1_0000];
        bus.InstallFastMemory(0, (uint)ram.Length - 1, ram, false, "RAM");
        CpuRiscV hart = new CpuRiscV(bus, Xlen.Rv64, CpuLevel.RV64GC.ToExtensions() | IsaExtensions.S);
        hart.Reset();
        hart.DirectRam = bus.OpenDirectWindow(0);
        CSRFile csrs = hart.State.Csrs;
        csrs.Write(CSRFile.PMPADDR0, 0x003F_FFFF_FFFF_FFFFul);
        csrs.Write(CSRFile.PMPCFG0, (ulong)(CSRFile.PMP_A_NAPOT | CSRFile.PMP_R | CSRFile.PMP_W | CSRFile.PMP_X));
        MapCodePage(ram, SpaceARoot, SpaceACode);
        MapCodePage(ram, SpaceBRoot, SpaceBCode);
        hart.State.PrivMode = CpuStateRiscV.PRIV_S;
        hart.Use(new CpuOptions { Jit = CpuJit.On });
        hart.JitThreshold = 1;
        return hart;
    }

    // root -> root + 0x1000 -> root + 0x2000, whose entry for CodeVa points at code. A PTE is
    // (PPN << 10) | flags, eight bytes; V = 0x01, R = 0x02, X = 0x08, A = 0x40.
    private static void MapCodePage(byte[] ram, uint root, uint code)
    {
        BinaryPrimitives.WriteUInt64LittleEndian(ram.AsSpan((int)root), ((ulong)(root + 0x1000) >> 12 << 10) | 0x01ul);
        BinaryPrimitives.WriteUInt64LittleEndian(ram.AsSpan((int)root + 0x1000), ((ulong)(root + 0x2000) >> 12 << 10) | 0x01ul);
        BinaryPrimitives.WriteUInt64LittleEndian(ram.AsSpan((int)(root + 0x2000 + (CodeVa >> 12) * 8)), ((ulong)code >> 12 << 10) | 0x4Bul);
    }

    // The registers cleared, satp set to the address space at root (a satp write, as the kernel
    // makes it switching processes), and 10 steps from CodeVa: the NOP, which runs as one step
    // (the hart learns the fetch page by fetching it after the satp write), the two ADDIs, then
    // the JAL to itself seven times. Returns how many of the steps generated code ran.
    private static long RunIn(CpuRiscV hart, uint root)
    {
        hart.State.Csrs.Write(CSRFile.SATP, (8ul << 60) | (root >> 12));
        hart.State.X10 = 0;
        hart.State.X11 = 0;
        hart.State.PC = CodeVa;
        long before = hart.JitSteps;
        int done = 0;
        while (done < 10) done += hart.RunAhead(10 - done);
        Assert.That(done, Is.EqualTo(10));
        Assert.That(hart.State.PC, Is.EqualTo((ulong)CodeVa + 12), "the JAL to itself holds the PC");
        return hart.JitSteps - before;
    }

    private static void PutAt(byte[] ram, uint at, uint[] words)
    {
        for (int i = 0; i < words.Length; i++) WriteWord(ram, (int)at + i * 4, words[i]);
    }

    // Two blocks that jump to each other for ever, the second at `second` (0x100 in the same page,
    // 0x1000 in the next). The zero word after each JAL is illegal, so it ends that block's walk
    // and each block is its own:
    //   0x000 ADDI x10, x10, 1             0x004 JAL x0, second - 4 (to second)    0x008 0
    //   second ADDI x11, x11, 1            second + 4 JAL x0, -(second + 4) (to 0x000)
    //   second + 8 0
    private static uint[] TwoBlockProgram(int second)
    {
        uint[] program = new uint[second / 4 + 3];
        program[0] = EncI(0x13, 10, 0, 10, 1);
        program[1] = EncJ(0x6F, 0, second - 4);
        program[second / 4] = EncI(0x13, 11, 0, 11, 1);
        program[second / 4 + 1] = EncJ(0x6F, 0, -(second + 4));
        return program;
    }

    private void Put(uint[] words) => WriteWords(_ram, words);

    private static void WriteWord(byte[] ram, int at, uint w)
    {
        ram[at] = (byte)w;
        ram[at + 1] = (byte)(w >> 8);
        ram[at + 2] = (byte)(w >> 16);
        ram[at + 3] = (byte)(w >> 24);
    }

    private static void WriteWords(byte[] ram, uint[] words)
    {
        for (int i = 0; i < words.Length; i++)
        {
            uint w = words[i];
            ram[i * 4] = (byte)w;
            ram[i * 4 + 1] = (byte)(w >> 8);
            ram[i * 4 + 2] = (byte)(w >> 16);
            ram[i * 4 + 3] = (byte)(w >> 24);
        }
    }

    // A second hart with the same program and the JIT off, to step one instruction at a time. Its
    // RAM is kept in _referenceRam.
    private CpuRiscV Reference(uint[] program)
    {
        CpuRiscV reference = NewHart(out byte[] ram);
        WriteWords(ram, program);
        _referenceRam = ram;
        return reference;
    }

    private static void Step(CpuRiscV reference, int steps)
    {
        for (int i = 0; i < steps; i++) reference.ExecuteOne();
    }

    // Every integer register, PC and the counts are the reference's.
    private void Same(CpuRiscV reference, string where = "")
    {
        for (int r = 0; r < 32; r++)
        {
            Assert.That(GetX(_cpu, r), Is.EqualTo(GetX(reference, r)), $"{where} x{r}");
        }
        Assert.That(_cpu.State.PC, Is.EqualTo(reference.State.PC), where + " pc");
        Assert.That(_cpu.State.Csrs.Minstret, Is.EqualTo(reference.State.Csrs.Minstret), where + " minstret");
        Assert.That(_cpu.TotalCycles, Is.EqualTo(reference.TotalCycles), where + " cycles");
    }

    private static unsafe ulong GetX(CpuRiscV cpu, int r)
    {
        fixed (ulong* x = &cpu.State.X0) return x[r];
    }

    private static CpuRiscV NewHart(out byte[] ram)
    {
        MachineBus bus = new MachineBus();
        ram = new byte[0x1_0000];
        bus.InstallFastMemory(0, (uint)ram.Length - 1, ram, false, "RAM");
        // RV64GC with Zbb, so the Zbb instructions the translator handles decode.
        CpuRiscV cpu = new CpuRiscV(bus, Xlen.Rv64, CpuLevel.RV64GC.ToExtensions() | IsaExtensions.Zbb);
        cpu.Reset();
        cpu.DirectRam = bus.OpenDirectWindow(0);
        return cpu;
    }
}
