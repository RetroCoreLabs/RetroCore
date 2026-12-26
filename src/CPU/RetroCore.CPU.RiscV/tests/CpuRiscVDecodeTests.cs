//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// Decode-table rules: reserved encodings trap, extension gating, the shared table.
/// </summary>
/// <remarks>
/// Spec rule (Vol I section 2.2 and the opcode listing): an encoding that matches no
/// instruction pattern is reserved and raises an illegal-instruction exception. Defect B4
/// in the RISC-V plan was the old decoder ignoring funct7 and the JALR funct3.
/// </remarks>
[TestFixture]
public class CpuRiscVDecodeTests : CpuRiscVTestFixture
{
    private const uint OP = 0b0110011;
    private const uint OP_IMM = 0b0010011;
    private const uint JALR = 0b1100111;
    private const uint SYSTEM = 0b1110011;
    private const uint MtvecBase = 0x200;

    public override void SetUp()
    {
        base.SetUp();
        _cpu.Registers.State.Csrs.Write(CSRFile.MTVEC, MtvecBase);
    }

    [Test]
    public void Add_ReservedFunct7_IsIllegal_AndLeavesRdUnchanged()
    {
        SetX(5, 7); SetX(6, 35); SetX(7, 0x1234);
        uint ir = EncR(OP, 7, 0b000, 5, 6, 0b0000101);
        LoadAndExecute(ir);
        AssertIllegal(ir);
        Assert.That(GetX(7), Is.EqualTo(0x1234u));
    }

    [Test]
    public void Sll_Funct7_0x20_IsIllegal()
    {
        uint ir = EncR(OP, 7, 0b001, 5, 6, 0b0100000);
        LoadAndExecute(ir);
        AssertIllegal(ir);
    }

    [Test]
    public void And_Funct7_0x20_IsIllegal_WithoutZbb()
    {
        // 0x20 with funct3 = 111 is Zbb's ANDN; without Zbb it is reserved.
        uint ir = EncR(OP, 7, 0b111, 5, 6, 0b0100000);
        LoadAndExecute(ir);
        AssertIllegal(ir);
    }

    [Test]
    public void Jalr_NonZeroFunct3_IsIllegal_AndDoesNotJump()
    {
        SetX(5, 0x100);
        uint ir = EncI(JALR, 1, 0b001, 5, 0);
        LoadAndExecute(ir);
        AssertIllegal(ir);
        Assert.That(GetX(1), Is.EqualTo(0u));
    }

    [Test]
    public void Slli_ShamtBit5_IsIllegal_OnRv32()
    {
        // RV32: SLLI with shamt[5] = 1 is reserved.
        uint ir = EncI(OP_IMM, 7, 0b001, 5, 32);
        LoadAndExecute(ir);
        AssertIllegal(ir);
    }

    [Test]
    public void Srai_WrongFunct7_IsIllegal()
    {
        uint ir = EncI(OP_IMM, 7, 0b101, 5, (0b0100001 << 5) | 3);
        LoadAndExecute(ir);
        AssertIllegal(ir);
    }

    [Test]
    public void Word_WithLowBitsNot11_IsIllegal_WithoutC()
    {
        // ADDI x7, x5, 1 with bits 1:0 cleared: a 16-bit encoding, and C is not enabled.
        uint ir = EncI(OP_IMM, 7, 0b000, 5, 1) & ~0x3u;
        LoadAndExecute(ir);
        AssertIllegal(ir);
    }

    [Test]
    public void Ecall_WithNonZeroRd_IsIllegal()
    {
        uint ir = 0x00000073u | (1u << 7);
        LoadAndExecute(ir);
        AssertIllegal(ir);
    }

    [Test]
    public void Disassembler_ShowsReservedEncodingAsUnknown()
    {
        uint ir = EncR(OP, 7, 0b000, 5, 6, 0b0000101);
        Assert.That(_cpu.Disassembler.DisassembleSingleInstruction(0, ir), Is.EqualTo("? 0x" + ir.ToString("X8")));
    }

    [Test]
    public void BaseTable_DoesNotContainM_MTableDoes()
    {
        uint mul = EncR(OP, 7, 0b000, 5, 6, 0b0000001);
        Assert.That(RiscVInstructionset.For(IsaExtensions.None).Decode(mul), Is.Null);
        Assert.That(RiscVInstructionset.For(IsaExtensions.M).Decode(mul)!.Mnemonic, Is.EqualTo("mul"));
    }

    [Test]
    public void Tables_AreSharedPerExtensionSet()
    {
        RiscVInstructionset first = RiscVInstructionset.For(IsaExtensions.M);
        Assert.That(RiscVInstructionset.For(IsaExtensions.M), Is.SameAs(first));
        Assert.That(_cpu.Instructionset, Is.SameAs(RiscVInstructionset.For(_cpu.EnabledExtensions)));
    }

    [Test]
    public void SystemFunct3Zero_DecodesEachInstruction()
    {
        RiscVInstructionset table = RiscVInstructionset.For(IsaExtensions.None);
        Assert.That(table.Decode(0x00000073u)!.Mnemonic, Is.EqualTo("ecall"));
        Assert.That(table.Decode(0x00100073u)!.Mnemonic, Is.EqualTo("ebreak"));
        Assert.That(table.Decode(0x30200073u)!.Mnemonic, Is.EqualTo("mret"));
        Assert.That(table.Decode(0x10500073u)!.Mnemonic, Is.EqualTo("wfi"));
        Assert.That(table.Decode(0x00200073u), Is.Null);
    }

    private void AssertIllegal(uint ir)
    {
        Assert.That(_cpu.Registers.State.Csrs.Read(CSRFile.MCAUSE), Is.EqualTo((uint)ExceptionCause.IllegalInstruction));
        Assert.That(_cpu.Registers.State.Csrs.Read(CSRFile.MTVAL), Is.EqualTo(ir));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)MtvecBase));
    }
}
