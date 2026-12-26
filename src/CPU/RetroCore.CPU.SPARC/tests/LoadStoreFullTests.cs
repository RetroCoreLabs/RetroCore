// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Comprehensive tests for SPARC load/store instructions.
/// LD(0x00), LDUB(0x01), LDUH(0x02), LDD(0x03), LDSB(0x09), LDSH(0x0A),
/// ST(0x04), STB(0x05), STH(0x06), STD(0x07), LDSTUB(0x0D), SWAP(0x0F).
///
/// Memory is big-endian. All addresses are [rs1 + rs2] or [rs1 + simm13].
/// v9 renames: LD→LDUW, ST→STW.
///
/// Reference: SPARC v8 manual Appendix B.1-B.8.
/// </summary>
[TestFixture]
public class LoadStoreFullTests
{
    private TestBus _bus = null!;
    private SPARCCpu _cpu = null!;

    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(0x100000);
        _cpu = new SPARCCpu(_bus, CpuLevel.CY7C601);
        _cpu.State.PC = 0x1000;
        _cpu.State.NPC = 0x1004;
        _cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
    }

    private void Execute(uint instruction)
    {
        _bus.WriteInstruction(_cpu.State.PC, instruction);
        _cpu.ExecuteOne();
    }

    // Memory instructions: op=11
    private static uint MemReg(int rd, int op3, int rs1, int rs2)
    {
        return (uint)((3 << 30) | (rd << 25) | (op3 << 19) | (rs1 << 14) | rs2);
    }

    private static uint MemImm(int rd, int op3, int rs1, int simm13)
    {
        return (uint)((3 << 30) | (rd << 25) | (op3 << 19) | (rs1 << 14) | (1 << 13) | (simm13 & 0x1FFF));
    }

    // Write a 32-bit word to memory (big-endian)
    private void WriteWord(uint addr, uint value)
    {
        _bus.WriteMemory(addr, (byte)(value >> 24));
        _bus.WriteMemory(addr + 1, (byte)(value >> 16));
        _bus.WriteMemory(addr + 2, (byte)(value >> 8));
        _bus.WriteMemory(addr + 3, (byte)value);
    }

    // Read a 32-bit word from memory (big-endian)
    private uint ReadWord(uint addr)
    {
        return ((uint)_bus.ReadMemory(addr) << 24) |
               ((uint)_bus.ReadMemory(addr + 1) << 16) |
               ((uint)_bus.ReadMemory(addr + 2) << 8) |
               _bus.ReadMemory(addr + 3);
    }

    #region LD — Load Word (op3=0x00)

    [Test]
    public void LD_BasicLoad()
    {
        WriteWord(0x2000, 0xDEADBEEF);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(MemImm(2, 0x00, 1, 0));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xDEADBEEFu));
    }

    [Test]
    public void LD_WithOffset()
    {
        WriteWord(0x2010, 0x12345678);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(MemImm(2, 0x00, 1, 0x10));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x12345678u));
    }

    [Test]
    public void LD_RegisterPlusRegister()
    {
        WriteWord(0x3000, 0xCAFEBABE);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0x1000);
        Execute(MemReg(3, 0x00, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0xCAFEBABEu));
    }

    [Test]
    public void LD_DisassemblyV8()
    {
        // LD [%g3 + %g4], %g5
        uint instr = MemReg(5, 0x00, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("ld [%g3 + %g4], %g5"));
    }

    [Test]
    public void LD_DisassemblyV9_Renamed_LDUW()
    {
        uint instr = MemReg(5, 0x00, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("lduw [%g3 + %g4], %g5"));
    }

    [Test]
    public void LD_DisassemblyV8_ZeroOffset()
    {
        // LD [%g3], %g5 — simm13=0
        uint instr = MemImm(5, 0x00, 3, 0);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("ld [%g3], %g5"));
    }

    [Test]
    public void LD_DisassemblyV8_WithOffset()
    {
        // LD [%g3 + 0x10], %g5
        uint instr = MemImm(5, 0x00, 3, 0x10);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("ld [%g3 + 0x10], %g5"));
    }

    #endregion

    #region LDUB — Load Unsigned Byte (op3=0x01)

    [Test]
    public void LDUB_BasicLoad()
    {
        _bus.WriteMemory(0x2000, 0xAB);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(MemImm(2, 0x01, 1, 0));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x000000ABu));
    }

    [Test]
    public void LDUB_ZeroExtended()
    {
        _bus.WriteMemory(0x2000, 0xFF);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(MemImm(2, 0x01, 1, 0));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x000000FFu), "Must zero-extend, not sign-extend");
    }

    [Test]
    public void LDUB_DisassemblyV8()
    {
        uint instr = MemImm(5, 0x01, 3, 0x10);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("ldub [%g3 + 0x10], %g5"));
    }

    #endregion

    #region LDUH — Load Unsigned Halfword (op3=0x02)

    [Test]
    public void LDUH_BasicLoad()
    {
        // Big-endian: 0xABCD at address 0x2000
        _bus.WriteMemory(0x2000, 0xAB);
        _bus.WriteMemory(0x2001, 0xCD);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(MemImm(2, 0x02, 1, 0));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x0000ABCDu));
    }

    [Test]
    public void LDUH_DisassemblyV8()
    {
        uint instr = MemReg(5, 0x02, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("lduh [%g3 + %g4], %g5"));
    }

    #endregion

    #region LDD — Load Doubleword (op3=0x03)

    [Test]
    public void LDD_LoadsTwoRegisters()
    {
        WriteWord(0x2000, 0x11111111);
        WriteWord(0x2004, 0x22222222);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        // LDD loads into rd and rd+1 (rd must be even)
        Execute(MemImm(2, 0x03, 1, 0)); // rd=2 → loads g2 and g3
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x11111111u));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0x22222222u));
    }

    [Test]
    public void LDD_DisassemblyV8()
    {
        uint instr = MemImm(4, 0x03, 3, 0x10);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("ldd [%g3 + 0x10], %g4"));
    }

    #endregion

    #region LDSB — Load Signed Byte (op3=0x09)

    [Test]
    public void LDSB_PositiveByte()
    {
        _bus.WriteMemory(0x2000, 0x7F);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(MemImm(2, 0x09, 1, 0));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x0000007Fu));
    }

    [Test]
    public void LDSB_NegativeByte_SignExtends()
    {
        _bus.WriteMemory(0x2000, 0x80);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(MemImm(2, 0x09, 1, 0));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xFFFFFF80u));
    }

    [Test]
    public void LDSB_DisassemblyV8()
    {
        uint instr = MemImm(5, 0x09, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("ldsb [%g3 + 0x4], %g5"));
    }

    #endregion

    #region LDSH — Load Signed Halfword (op3=0x0A)

    [Test]
    public void LDSH_PositiveHalfword()
    {
        _bus.WriteMemory(0x2000, 0x7F);
        _bus.WriteMemory(0x2001, 0xFF);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(MemImm(2, 0x0A, 1, 0));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x00007FFFu));
    }

    [Test]
    public void LDSH_NegativeHalfword_SignExtends()
    {
        _bus.WriteMemory(0x2000, 0x80);
        _bus.WriteMemory(0x2001, 0x00);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(MemImm(2, 0x0A, 1, 0));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xFFFF8000u));
    }

    [Test]
    public void LDSH_DisassemblyV8()
    {
        uint instr = MemReg(5, 0x0A, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("ldsh [%g3 + %g4], %g5"));
    }

    #endregion

    #region ST — Store Word (op3=0x04)

    [Test]
    public void ST_BasicStore()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0xDEADBEEF);
        Execute(MemImm(2, 0x04, 1, 0));
        Assert.That(ReadWord(0x2000), Is.EqualTo(0xDEADBEEFu));
    }

    [Test]
    public void ST_WithOffset()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0x12345678);
        Execute(MemImm(2, 0x04, 1, 0x10));
        Assert.That(ReadWord(0x2010), Is.EqualTo(0x12345678u));
    }

    [Test]
    public void ST_DisassemblyV8()
    {
        uint instr = MemImm(5, 0x04, 3, 0x10);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("st %g5, [%g3 + 0x10]"));
    }

    [Test]
    public void ST_DisassemblyV9_Renamed_STW()
    {
        uint instr = MemImm(5, 0x04, 3, 0x10);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("stw %g5, [%g3 + 0x10]"));
    }

    #endregion

    #region STB — Store Byte (op3=0x05)

    [Test]
    public void STB_BasicStore()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0x000000AB);
        Execute(MemImm(2, 0x05, 1, 0));
        Assert.That(_bus.ReadMemory(0x2000), Is.EqualTo(0xAB));
    }

    [Test]
    public void STB_OnlyStoresLowByte()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0xFFFFFFAB);
        Execute(MemImm(2, 0x05, 1, 0));
        Assert.That(_bus.ReadMemory(0x2000), Is.EqualTo(0xAB));
    }

    [Test]
    public void STB_DisassemblyV8()
    {
        uint instr = MemImm(5, 0x05, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("stb %g5, [%g3 + 0x4]"));
    }

    #endregion

    #region STH — Store Halfword (op3=0x06)

    [Test]
    public void STH_BasicStore()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0x0000ABCD);
        Execute(MemImm(2, 0x06, 1, 0));
        Assert.That(_bus.ReadMemory(0x2000), Is.EqualTo(0xAB)); // big-endian high byte
        Assert.That(_bus.ReadMemory(0x2001), Is.EqualTo(0xCD)); // big-endian low byte
    }

    [Test]
    public void STH_DisassemblyV8()
    {
        uint instr = MemReg(5, 0x06, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("sth %g5, [%g3 + %g4]"));
    }

    #endregion

    #region STD — Store Doubleword (op3=0x07)

    [Test]
    public void STD_StoresTwoRegisters()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0x11111111);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0x22222222);
        Execute(MemImm(2, 0x07, 1, 0)); // STD %g2, [%g1]
        Assert.That(ReadWord(0x2000), Is.EqualTo(0x11111111u));
        Assert.That(ReadWord(0x2004), Is.EqualTo(0x22222222u));
    }

    [Test]
    public void STD_DisassemblyV8()
    {
        uint instr = MemImm(4, 0x07, 3, 0);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("std %g4, [%g3]"));
    }

    #endregion

    #region LDSTUB — Atomic Load-Store Unsigned Byte (op3=0x0D)

    [Test]
    public void LDSTUB_ReadsAndWrites0xFF()
    {
        _bus.WriteMemory(0x2000, 0x42);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(MemImm(2, 0x0D, 1, 0));
        // rd gets the old byte value (zero-extended)
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x00000042u));
        // Memory location is set to 0xFF
        Assert.That(_bus.ReadMemory(0x2000), Is.EqualTo(0xFF));
    }

    [Test]
    public void LDSTUB_DisassemblyV8()
    {
        uint instr = MemImm(5, 0x0D, 3, 0);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("ldstub [%g3], %g5"));
    }

    #endregion

    #region SWAP — Atomic Swap (op3=0x0F, v8+)

    [Test]
    public void SWAP_ExchangesRegisterAndMemory()
    {
        WriteWord(0x2000, 0xAAAAAAAA);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0xBBBBBBBB);
        Execute(MemImm(2, 0x0F, 1, 0));
        // rd gets old memory value, memory gets old rd value
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xAAAAAAAAu));
        Assert.That(ReadWord(0x2000), Is.EqualTo(0xBBBBBBBBu));
    }

    [Test]
    public void SWAP_DisassemblyV8()
    {
        uint instr = MemImm(5, 0x0F, 3, 0);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("swap [%g3], %g5"));
    }

    #endregion

    #region Load/Store do NOT set condition codes

    [Test]
    public void LD_DoesNotSetFlags()
    {
        _cpu.State.ICC_Z = 1;
        WriteWord(0x2000, 0xFFFFFFFF);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(MemImm(2, 0x00, 1, 0));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1), "LD must not modify flags");
    }

    #endregion

    #region Negative offset addressing

    [Test]
    public void LD_NegativeOffset()
    {
        WriteWord(0x1FF0, 0xCAFEBABE);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(MemImm(2, 0x00, 1, -16)); // [%g1 - 16]
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xCAFEBABEu));
    }

    [Test]
    public void LD_DisassemblyV8_NegativeOffset()
    {
        uint instr = MemImm(5, 0x00, 3, -16);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("ld [%g3 - 0x10], %g5"));
    }

    #endregion

    #region g0-as-destination — load to g0 discarded

    [Test]
    public void LD_WriteToG0_Discarded()
    {
        WriteWord(0x2000, 0xDEADBEEF);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(MemImm(0, 0x00, 1, 0)); // LD [%g1], %g0
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 0), Is.EqualTo(0u));
    }

    #endregion
}
