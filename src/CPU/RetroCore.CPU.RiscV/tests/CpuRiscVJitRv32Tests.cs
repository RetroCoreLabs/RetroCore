//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   The RISC-V Instruction Set Manual, Volume I: Unprivileged ISA (20240411): RV32I (XLEN 32:
//   every result, address and PC is 32 bits; shift amounts are 5 bits), the M extension's results
//   for division by zero and signed overflow, and JALR clearing bit 0 of its target. Every
//   expected value below is worked out from those rules by hand. The hart keeps an RV32
//   register sign-extended to 64 bits and the PC zero-extended (Xlen.cs, Rv32.Fix and Rv32.Zext),
//   so a 32-bit value v reads back as (ulong)(long)(int)v.
//

using System;
using MachineBus = RetroCore.SystemBus.SystemBus;
using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// The JIT's translator on an RV32 hart: each instruction gives the RV32 result as generated
/// x86-64 code, and addresses, jump targets and link addresses are the 32-bit ones. The RAM
/// spans 0x80000000, where a 64-bit sum and a 32-bit one part.
/// </summary>
[TestFixture]
public class CpuRiscVJitRv32Tests : CpuRiscVTestFixture
{
    // RAM from 0x7FFF0000 to 0x8000FFFF: code runs at Base and at High.
    private const uint RamStart = 0x7FFF_0000u;
    private const int RamBytes = 0x2_0000;
    private const uint Base = 0x7FFF_0000u;
    private const uint High = 0x8000_0000u;

    private byte[] _ram = null!;

    [SetUp]
    public override void SetUp()
    {
        if (!RetroCore.NativeCode.ExecutableMemory.IsSupported) Assert.Fail("the JIT runs only on x86-64 Windows and Linux; this host is neither");
        _cpu = NewHart(IsaExtensions.None, out _ram);
    }

    // R-type: rd = x10, rs1 = x11, rs2 = x12, as 32-bit values.
    [TestCase(0u, 0x00u, 0x7FFF_FFFFu, 1u, 0x8000_0000u, TestName = "ADD past the largest positive word")]
    [TestCase(0u, 0x00u, 0xFFFF_FFFFu, 1u, 0u, TestName = "ADD wraps at 32 bits")]
    [TestCase(0u, 0x20u, 0u, 1u, 0xFFFF_FFFFu, TestName = "SUB below zero")]
    [TestCase(0u, 0x20u, 0x8000_0000u, 1u, 0x7FFF_FFFFu, TestName = "SUB below the most negative word")]
    [TestCase(1u, 0x00u, 1u, 31u, 0x8000_0000u, TestName = "SLL by 31")]
    [TestCase(1u, 0x00u, 1u, 32u, 1u, TestName = "SLL uses the low 5 bits of rs2")]
    [TestCase(2u, 0x00u, 0xFFFF_FFFFu, 1u, 1u, TestName = "SLT signed")]
    [TestCase(3u, 0x00u, 0xFFFF_FFFFu, 1u, 0u, TestName = "SLTU unsigned")]
    [TestCase(3u, 0x00u, 1u, 0x8000_0000u, 1u, TestName = "SLTU below the top half")]
    [TestCase(4u, 0x00u, 0xF0F0_F0F0u, 0xFFFF_0000u, 0x0F0F_F0F0u, TestName = "XOR")]
    [TestCase(5u, 0x00u, 0x8000_0000u, 1u, 0x4000_0000u, TestName = "SRL brings in zeros")]
    [TestCase(5u, 0x00u, 0x8000_0000u, 31u, 1u, TestName = "SRL by 31")]
    [TestCase(5u, 0x00u, 0x8000_0000u, 33u, 0x4000_0000u, TestName = "SRL uses the low 5 bits of rs2")]
    [TestCase(5u, 0x20u, 0x8000_0000u, 31u, 0xFFFF_FFFFu, TestName = "SRA brings in the sign")]
    [TestCase(6u, 0x00u, 0x8000_0000u, 0x0000_0001u, 0x8000_0001u, TestName = "OR")]
    [TestCase(7u, 0x00u, 0xFFFF_FFFFu, 0x8000_00F0u, 0x8000_00F0u, TestName = "AND")]
    [TestCase(0u, 0x01u, 0x0001_0000u, 0x0001_0000u, 0u, TestName = "MUL keeps the low word")]
    [TestCase(0u, 0x01u, 0x7FFF_FFFFu, 2u, 0xFFFF_FFFEu, TestName = "MUL into the sign bit")]
    [TestCase(1u, 0x01u, 0x8000_0000u, 0x8000_0000u, 0x4000_0000u, TestName = "MULH of the most negative squared")]
    [TestCase(1u, 0x01u, 0xFFFF_FFFFu, 1u, 0xFFFF_FFFFu, TestName = "MULH of minus one")]
    [TestCase(2u, 0x01u, 0xFFFF_FFFFu, 0xFFFF_FFFFu, 0xFFFF_FFFFu, TestName = "MULHSU minus one by the largest unsigned")]
    [TestCase(2u, 0x01u, 2u, 0x8000_0000u, 1u, TestName = "MULHSU rs2 unsigned")]
    [TestCase(3u, 0x01u, 0xFFFF_FFFFu, 0xFFFF_FFFFu, 0xFFFF_FFFEu, TestName = "MULHU of the largest unsigned squared")]
    [TestCase(4u, 0x01u, 0x8000_0000u, 0xFFFF_FFFFu, 0x8000_0000u, TestName = "DIV overflow gives the dividend")]
    [TestCase(4u, 0x01u, 7u, 0u, 0xFFFF_FFFFu, TestName = "DIV by zero gives all ones")]
    [TestCase(4u, 0x01u, 0xFFFF_FFF9u, 2u, 0xFFFF_FFFDu, TestName = "DIV rounds toward zero")]
    [TestCase(5u, 0x01u, 0xFFFF_FFFEu, 2u, 0x7FFF_FFFFu, TestName = "DIVU unsigned")]
    [TestCase(5u, 0x01u, 7u, 0u, 0xFFFF_FFFFu, TestName = "DIVU by zero gives all ones")]
    [TestCase(6u, 0x01u, 0x8000_0000u, 0xFFFF_FFFFu, 0u, TestName = "REM overflow gives zero")]
    [TestCase(6u, 0x01u, 0xFFFF_FFF9u, 2u, 0xFFFF_FFFFu, TestName = "REM takes the dividend's sign")]
    [TestCase(6u, 0x01u, 0x8000_0005u, 0u, 0x8000_0005u, TestName = "REM by zero gives the dividend")]
    [TestCase(7u, 0x01u, 0xFFFF_FFFFu, 0x10u, 0xFu, TestName = "REMU unsigned")]
    [TestCase(7u, 0x01u, 0x8000_0005u, 0u, 0x8000_0005u, TestName = "REMU by zero gives the dividend")]
    public void AnRType_InTheBlock_GivesTheRv32Value(uint f3, uint f7, uint x11, uint x12, uint expected)
    {
        Put(Base, EncR(0x33, 10, f3, 11, 12, f7), Loop());
        SetX(11, x11);
        SetX(12, x12);
        RunTwo();
        Assert.That(GetX64(10), Is.EqualTo(Legal(expected)));
    }

    // I-type: rd = x10, rs1 = x11.
    [TestCase(0u, 1, 0x7FFF_FFFFu, 0x8000_0000u, TestName = "ADDI past the largest positive word")]
    [TestCase(0u, 1, 0xFFFF_FFFFu, 0u, TestName = "ADDI wraps at 32 bits")]
    [TestCase(1u, 31, 1u, 0x8000_0000u, TestName = "SLLI by 31")]
    [TestCase(5u, 4, 0x8000_0000u, 0x0800_0000u, TestName = "SRLI brings in zeros")]
    [TestCase(5u, 0x400 | 4, 0x8000_0000u, 0xF800_0000u, TestName = "SRAI brings in the sign")]
    [TestCase(2u, 0, 0xFFFF_FFFFu, 1u, TestName = "SLTI signed")]
    [TestCase(3u, -1, 5u, 1u, TestName = "SLTIU against the largest unsigned")]
    [TestCase(4u, -1, 0x8000_0000u, 0x7FFF_FFFFu, TestName = "XORI with minus one")]
    [TestCase(6u, 1, 0x8000_0000u, 0x8000_0001u, TestName = "ORI")]
    [TestCase(7u, -16, 0x8000_00FFu, 0x8000_00F0u, TestName = "ANDI")]
    public void AnIType_InTheBlock_GivesTheRv32Value(uint f3, int imm, uint x11, uint expected)
    {
        Put(Base, EncI(0x13, 10, f3, 11, imm), Loop());
        SetX(11, x11);
        RunTwo();
        Assert.That(GetX64(10), Is.EqualTo(Legal(expected)));
    }

    [Test]
    public void LuiAndAuipc_InTheBlock_AreSignExtendedWords()
    {
        // At Base (0x7FFF0000): LUI x10, 0x80000; at Base + 4: AUIPC x11, 0x80000
        // (0x7FFF0004 + 0x80000000 = 0xFFFF0004).
        Put(Base, EncU(0x37, 10, unchecked((int)0x8000_0000u)), EncU(0x17, 11, unchecked((int)0x8000_0000u)), Loop());
        _cpu.State.PC = Base;
        int ran = _cpu.RunAhead(3);
        Assert.That(ran, Is.EqualTo(3));
        Assert.That(_cpu.JitSteps, Is.EqualTo(3L), "all three ran as generated code");
        Assert.That(GetX64(10), Is.EqualTo(Legal(0x8000_0000u)), "LUI");
        Assert.That(GetX64(11), Is.EqualTo(Legal(0xFFFF_0004u)), "AUIPC");
    }

    [Test]
    public void JalAboveTheLine_LinksASignExtendedWord()
    {
        // At High (0x80000000): AUIPC x11, 0; at 0x80000004: JAL x1, +8 (to 0x8000000C);
        // 0x8000000C: loop.
        Put(High, EncU(0x17, 11, 0), EncJ(0x6F, 1, 8), Loop(), Loop());
        _cpu.State.PC = High;
        _cpu.RunAhead(3);
        Assert.That(_cpu.JitSteps, Is.GreaterThanOrEqualTo(2L), "AUIPC and JAL ran as generated code");
        Assert.That(GetX64(11), Is.EqualTo(Legal(High)), "AUIPC at 0x80000000");
        Assert.That(GetX64(1), Is.EqualTo(Legal(High + 8)), "the link of the JAL at 0x80000004");
        Assert.That(_cpu.State.PC, Is.EqualTo((ulong)(High + 12)), "the PC is the 32-bit address, not sign-extended");
    }

    [Test]
    public void JalrAcrossTheLine_JumpsToThe32BitTarget()
    {
        // At Base: JALR x1, -0x20(x11) with x11 = 0x80000010: the target is 0x7FFFFFF0 in 32 bits
        // (0xFFFFFFFF7FFFFFF0 in 64). 0x7FFFFFF0: loop.
        Put(Base, EncI(0x67, 1, 0, 11, -0x20));
        Put(0x7FFF_FFF0u, Loop());
        SetX(11, 0x8000_0010u);
        _cpu.State.PC = Base;
        _cpu.RunAhead(2);   // a budget below 2 is always one step of the hart's own
        Assert.That(_cpu.JitSteps, Is.GreaterThanOrEqualTo(1L), "the JALR ran as generated code");
        Assert.That(_cpu.State.PC, Is.EqualTo(0x7FFF_FFF0ul), "the 32-bit target");
        Assert.That(GetX64(1), Is.EqualTo(Legal(Base + 4)), "the link");
    }

    [Test]
    public void ABranchAcrossTheLine_GoesToThe32BitTarget()
    {
        // At 0x80000000: BEQ x0, x0, -0x10 (to 0x7FFFFFF0, in another page). 0x7FFFFFF0: loop.
        Put(High, EncB(0x63, 0, 0, 0, -0x10));
        Put(0x7FFF_FFF0u, Loop());
        _cpu.State.PC = High;
        _cpu.RunAhead(2);   // a budget below 2 is always one step of the hart's own
        Assert.That(_cpu.JitSteps, Is.GreaterThanOrEqualTo(1L), "the branch ran as generated code");
        Assert.That(_cpu.State.PC, Is.EqualTo(0x7FFF_FFF0ul));
    }

    [Test]
    public void ALoadAndStoreAcrossTheLine_UseThe32BitAddress_InTheBlock()
    {
        // At Base: SW x13, -0x20(x11); LW x14, -0x20(x11); JAL x0, -8 (back to the SW), with
        // x11 = 0x80000010: the address is 0x7FFFFFF0 in 32 bits, in RAM; in 64 bits it would be
        // 0xFFFFFFFF7FFFFFF0, a page the hart never puts in the JIT's tables, so the block would
        // leave at the store every time.
        Put(Base, EncS(0x23, 2, 11, 13, -0x20), EncI(0x03, 14, 2, 11, -0x20), EncJ(0x6F, 0, -8));
        SetX(11, 0x8000_0010u);
        SetX(13, 0x8765_4321u);
        _cpu.State.PC = Base;
        for (int i = 0; i < 4; i++) _cpu.RunAhead(3);
        Assert.That(BitConverter.ToUInt32(_ram, (int)(0x7FFF_FFF0u - RamStart)), Is.EqualTo(0x8765_4321u), "the word stored at 0x7FFFFFF0");
        Assert.That(GetX64(14), Is.EqualTo(Legal(0x8765_4321u)), "LW sign-extends the word");
        Assert.That(_cpu.JitSteps, Is.GreaterThanOrEqualTo(3L), "a whole pass, the store and load included, ran as generated code");
    }

    [Test]
    public void AnAmoAcrossTheLine_UsesThe32BitAddress_AndGivesTheOldWordSignExtended()
    {
        // At Base: AMOADD.W x10, x12, (x11); JAL x0, -4. x11 = 0x7FFFFFF0, memory 0x80000000
        // there. Exactly 8 instructions run, so 4 AMOs, however the calls split them.
        uint amoadd = EncR(0x2F, 10, 2, 11, 12, 0);           // funct5 0, aq and rl clear
        _cpu = NewHart(IsaExtensions.A, out _ram);
        Put(Base, amoadd, EncJ(0x6F, 0, -4));
        Put(0x7FFF_FFF0u, 0x8000_0000u);
        SetX(11, 0x7FFF_FFF0u);
        SetX(12, 1u);
        _cpu.State.PC = Base;
        int done = 0;
        while (done < 8) done += _cpu.RunAhead(8 - done);
        Assert.That(_cpu.JitSteps, Is.GreaterThanOrEqualTo(1L), "the AMO ran as generated code");
        Assert.That(BitConverter.ToUInt32(_ram, (int)(0x7FFF_FFF0u - RamStart)), Is.EqualTo(0x8000_0004u), "four adds of 1");
        Assert.That(GetX64(10), Is.EqualTo(Legal(0x8000_0003u)), "the old word before the last add, sign-extended");
    }

    // Zbb R-type (OP): rd = x10, rs1 = x11, rs2 = x12. Values from Vol I 29.1.9 with XLEN 32.
    [TestCase(7u, 0x20u, 0xF0F0_F0F0u, 0xFFFF_0000u, 0x0000_F0F0u, TestName = "ANDN")]
    [TestCase(6u, 0x20u, 0u, 0x0000_FFFFu, 0xFFFF_0000u, TestName = "ORN")]
    [TestCase(4u, 0x20u, 0x0F0F_0F0Fu, 0xFFFF_FFFFu, 0x0F0F_0F0Fu, TestName = "XNOR")]
    [TestCase(6u, 0x05u, 0xFFFF_FFFFu, 1u, 1u, TestName = "MAX signed")]
    [TestCase(7u, 0x05u, 0xFFFF_FFFFu, 1u, 0xFFFF_FFFFu, TestName = "MAXU unsigned")]
    [TestCase(4u, 0x05u, 0xFFFF_FFFFu, 1u, 0xFFFF_FFFFu, TestName = "MIN signed")]
    [TestCase(5u, 0x05u, 0xFFFF_FFFFu, 1u, 1u, TestName = "MINU unsigned")]
    [TestCase(5u, 0x05u, 0x8000_0000u, 0x7FFF_FFFFu, 0x7FFF_FFFFu, TestName = "MINU across the sign bit")]
    [TestCase(1u, 0x30u, 0x8000_0001u, 1u, 3u, TestName = "ROL wraps bit 31 into bit 0")]
    [TestCase(1u, 0x30u, 0x8000_0001u, 33u, 3u, TestName = "ROL uses the low 5 bits of rs2")]
    [TestCase(5u, 0x30u, 1u, 1u, 0x8000_0000u, TestName = "ROR wraps bit 0 into bit 31")]
    public void AZbbRType_InTheBlock_GivesTheRv32Value(uint f3, uint f7, uint x11, uint x12, uint expected)
    {
        _cpu = NewHart(IsaExtensions.Zbb, out _ram);
        Put(Base, EncR(0x33, 10, f3, 11, 12, f7), Loop());
        SetX(11, x11);
        SetX(12, x12);
        RunTwo();
        Assert.That(GetX64(10), Is.EqualTo(Legal(expected)));
    }

    // Zbb on OP-IMM, the imm[11:0] field and funct3: rd = x10, rs1 = x11.
    [TestCase(0x600, 1u, 1u, 31u, TestName = "CLZ counts in 32 bits")]
    [TestCase(0x600, 1u, 0u, 32u, TestName = "CLZ of zero is 32")]
    [TestCase(0x600, 1u, 0x8000_0000u, 0u, TestName = "CLZ of the sign bit")]
    [TestCase(0x601, 1u, 0u, 32u, TestName = "CTZ of zero is 32")]
    [TestCase(0x601, 1u, 0x8000_0000u, 31u, TestName = "CTZ of the sign bit")]
    [TestCase(0x602, 1u, 0xFFFF_FFFFu, 32u, TestName = "CPOP counts 32 bits, not the sign-extended 64")]
    [TestCase(0x602, 1u, 0x8000_0001u, 2u, TestName = "CPOP")]
    [TestCase(0x604, 1u, 0x0000_0080u, 0xFFFF_FF80u, TestName = "SEXT.B")]
    [TestCase(0x605, 1u, 0x0000_8000u, 0xFFFF_8000u, TestName = "SEXT.H")]
    [TestCase(0x600 | 1, 5u, 1u, 0x8000_0000u, TestName = "RORI by 1")]
    [TestCase(0x600 | 8, 5u, 0x1234_5678u, 0x7812_3456u, TestName = "RORI by 8")]
    [TestCase(0x287, 5u, 0x0001_0000u, 0x00FF_0000u, TestName = "ORC.B")]
    [TestCase(0x287, 5u, 0x0100_0000u, 0xFF00_0000u, TestName = "ORC.B of a positive word with a top byte gives a negative one")]
    [TestCase(0x287, 5u, 0u, 0u, TestName = "ORC.B of zero")]
    [TestCase(0x698, 5u, 0x1234_5680u, 0x8056_3412u, TestName = "REV8, RV32's encoding")]
    [TestCase(0x698, 5u, 0x8000_0001u, 0x0100_0080u, TestName = "REV8 of a negative word")]
    public void AZbbIType_InTheBlock_GivesTheRv32Value(int imm, uint f3, uint x11, uint expected)
    {
        _cpu = NewHart(IsaExtensions.Zbb, out _ram);
        Put(Base, EncI(0x13, 10, f3, 11, imm), Loop());
        SetX(11, x11);
        RunTwo();
        Assert.That(GetX64(10), Is.EqualTo(Legal(expected)));
    }

    [Test]
    public void ZextH_WithRv32sEncoding_InTheBlock_GivesTheLowHalfword()
    {
        // ZEXT.H on RV32 is OP, funct7 0x04, funct3 4 and the rs2 field 0 (with another rs2 the
        // word is PACK, of Zbkb, which this hart does not have).
        _cpu = NewHart(IsaExtensions.Zbb, out _ram);
        Put(Base, EncR(0x33, 10, 4, 11, 0, 0x04), Loop());
        SetX(11, 0xFFFF_8000u);
        RunTwo();
        Assert.That(GetX64(10), Is.EqualTo(Legal(0x0000_8000u)));
    }

    [Test]
    public void TheRv64OnlyZbbEncodings_AreNotTranslated_OnAnRv32Hart()
    {
        // REV8 with RV64's encoding (imm 0x6B8) is not an RV32 instruction: the block holds only
        // the instruction before it, and the hart raises illegal-instruction on it.
        _cpu = NewHart(IsaExtensions.Zbb, out _ram);
        Put(Base, EncI(0x13, 11, 0, 0, 1), EncI(0x13, 10, 5, 11, 0x6B8), Loop());
        _cpu.State.PC = Base;
        _cpu.RunAhead(3);
        Assert.That(_cpu.JitSteps, Is.EqualTo(1L), "only the ADDI ran as generated code");
        _cpu.RunAhead(3);
        Assert.That(_cpu.State.Csrs.Mcause, Is.EqualTo(2ul), "illegal instruction");
    }

    // Runs the instruction at Base and the loop after it: one block, both as generated code.
    private void RunTwo()
    {
        _cpu.State.PC = Base;
        int ran = _cpu.RunAhead(2);
        Assert.That(ran, Is.EqualTo(2), "the block ran both instructions");
        Assert.That(_cpu.JitSteps, Is.EqualTo(2L), "both ran as generated code");
    }

    [Test]
    public void ReadingSstatus_WithFsDirty_GivesSdInBit31_SignExtended()
    {
        // RV32's sstatus has SD in bit 31 (Vol II, "Supervisor Status Register (sstatus)"); the
        // hart keeps the 32-bit value sign-extended. FS Dirty (0x6000) and SIE (0x2).
        _cpu = NewHart(IsaExtensions.S, out _ram);
        _cpu.State.PC = Base;
        Put(Base, EncI(0x73, 10, 2, 0, 0x100), Loop());
        _cpu.State.Csrs.Mstatus |= 0x6002u;

        _cpu.RunAhead(4);

        Assert.That(GetX64(10), Is.EqualTo(Legal(0x8000_6002u)));
        Assert.That(_cpu.JitSteps, Is.GreaterThan(0L), "ran as generated code");
    }

    [Test]
    public void CsrrwSstatus_WithAllOnes_SetsOnlyTheWritableBits_AndGivesTheOldValue()
    {
        // Writable: SIE 0x2, SPIE 0x20, SPP 0x100, FS 0x6000, SUM 0x40000, MXR 0x80000.
        _cpu = NewHart(IsaExtensions.S, out _ram);
        _cpu.State.PC = Base;
        Put(Base, EncI(0x73, 10, 1, 11, 0x100), Loop());
        uint before = _cpu.State.Csrs.Mstatus;
        _cpu.State.X11 = Legal(0xFFFF_FFFFu);

        _cpu.RunAhead(4);

        Assert.That(_cpu.State.Csrs.Mstatus, Is.EqualTo(before | 0x000C_6122u));
        Assert.That(GetX64(10), Is.EqualTo(Legal(before & 0x000C_6122u)), "the old sstatus");
        Assert.That(_cpu.JitSteps, Is.GreaterThan(0L), "ran as generated code");
    }

    // JAL x0, 0: a jump to itself.
    private static uint Loop() => EncJ(0x6F, 0, 0);

    // A 32-bit value as an RV32 register holds it: sign-extended.
    private static ulong Legal(uint value) => (ulong)(long)(int)value;

    private void Put(uint at, params uint[] words)
    {
        for (int i = 0; i < words.Length; i++)
        {
            BitConverter.TryWriteBytes(_ram.AsSpan((int)(at - RamStart) + i * 4, 4), words[i]);
        }
    }

    // The whole 64-bit slot, so a test sees whether the value is sign-extended.
    private unsafe ulong GetX64(int r)
    {
        fixed (ulong* x = &_cpu.State.X0) return x[r];
    }

    private static CpuRiscV NewHart(IsaExtensions extra, out byte[] ram)
    {
        MachineBus bus = new MachineBus();
        ram = new byte[RamBytes];
        bus.InstallFastMemory(RamStart, RamStart + (uint)RamBytes - 1, ram, false, "RAM");
        CpuRiscV cpu = new CpuRiscV(bus, Xlen.Rv32, CpuLevel.RV32GC.ToExtensions() | extra);
        cpu.Reset();
        cpu.DirectRam = bus.OpenDirectWindow(RamStart);
        cpu.Use(new CpuOptions { Jit = CpuJit.On });
        cpu.JitThreshold = 1;
        return cpu;
    }
}
