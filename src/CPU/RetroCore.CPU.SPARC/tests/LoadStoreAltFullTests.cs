// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Comprehensive tests for SPARC alternate address space load/store instructions.
/// LDA(0x10), LDUBA(0x11), LDUHA(0x12), LDDA(0x13), STA(0x14), STBA(0x15),
/// STHA(0x16), STDA(0x17), LDSBA(0x19), LDSHA(0x1A), LDSTUBA(0x1D), SWAPA(0x1F).
///
/// All are privileged in v7/v8 (supervisor mode required, trap if S=0).
/// Encoding: op=11, i=0, ASI in bits [12:5], rs2 in bits [4:0].
/// Note: i=1 is illegal for alternate space instructions in v8.
///
/// Reference: SPARC v8 manual Section B.1, SPARC v9 manual Appendix A.
/// </summary>
[TestFixture]
public class LoadStoreAltFullTests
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
        _cpu.State.TBR = 0xFF000000;
    }

    private void Execute(uint instruction)
    {
        _bus.WriteInstruction(_cpu.State.PC, instruction);
        _cpu.ExecuteOne();
    }

    // Alternate space encoding: op=11, rd, op3, rs1, i=0, ASI(8bits), rs2(5bits)
    private static uint MemAlt(int rd, int op3, int rs1, int asi, int rs2)
    {
        return (uint)((3 << 30) | (rd << 25) | (op3 << 19) | (rs1 << 14) | ((asi & 0xFF) << 5) | (rs2 & 0x1F));
    }

    private void WriteWord(uint addr, uint value)
    {
        _bus.WriteMemory(addr, (byte)(value >> 24));
        _bus.WriteMemory(addr + 1, (byte)(value >> 16));
        _bus.WriteMemory(addr + 2, (byte)(value >> 8));
        _bus.WriteMemory(addr + 3, (byte)value);
    }

    private uint ReadWord(uint addr)
    {
        return ((uint)_bus.ReadMemory(addr) << 24) |
               ((uint)_bus.ReadMemory(addr + 1) << 16) |
               ((uint)_bus.ReadMemory(addr + 2) << 8) |
               _bus.ReadMemory(addr + 3);
    }

    #region LDA — Load Word from Alternate Space (op3=0x10)

    [Test]
    public void LDA_BasicLoad_Supervisor()
    {
        WriteWord(0x2000, 0xDEADBEEF);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0); // rs2=0, offset=0
        Execute(MemAlt(3, 0x10, 1, 0x0B, 2)); // ASI=0x0B (supervisor data)
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0xDEADBEEFu));
    }

    [Test]
    public void LDA_UserMode_TrapsPrivileged()
    {
        // Clear supervisor bit
        _cpu.State.PSR &= ~CpuState.PSR_S;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        Execute(MemAlt(3, 0x10, 1, 0x0B, 2));
        // Should trap — TT_PRIVILEGED_INSTRUCTION = 0x03
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000030u));
    }

    [Test]
    public void LDA_DisassemblyV8()
    {
        // LDA uses register addressing only (i=0)
        uint instr = MemAlt(5, 0x10, 3, 0x0B, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("lda [%g3 + %g4], %g5"));
    }

    #endregion

    #region LDUBA (op3=0x11)

    [Test]
    public void LDUBA_BasicLoad()
    {
        _bus.WriteMemory(0x2000, 0xAB);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        Execute(MemAlt(3, 0x11, 1, 0x0B, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0x000000ABu));
    }

    [Test]
    public void LDUBA_DisassemblyV8()
    {
        uint instr = MemAlt(5, 0x11, 3, 0x0B, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("lduba [%g3 + %g4], %g5"));
    }

    #endregion

    #region LDUHA (op3=0x12)

    [Test]
    public void LDUHA_BasicLoad()
    {
        _bus.WriteMemory(0x2000, 0xAB);
        _bus.WriteMemory(0x2001, 0xCD);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        Execute(MemAlt(3, 0x12, 1, 0x0B, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0x0000ABCDu));
    }

    [Test]
    public void LDUHA_DisassemblyV8()
    {
        uint instr = MemAlt(5, 0x12, 3, 0x0B, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("lduha [%g3 + %g4], %g5"));
    }

    #endregion

    #region STA (op3=0x14)

    [Test]
    public void STA_BasicStore()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0xCAFEBABE);
        Execute(MemAlt(3, 0x14, 1, 0x0B, 2));
        Assert.That(ReadWord(0x2000), Is.EqualTo(0xCAFEBABEu));
    }

    [Test]
    public void STA_UserMode_TrapsPrivileged()
    {
        _cpu.State.PSR &= ~CpuState.PSR_S;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0x12345678);
        Execute(MemAlt(3, 0x14, 1, 0x0B, 2));
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000030u));
    }

    [Test]
    public void STA_DisassemblyV8()
    {
        uint instr = MemAlt(5, 0x14, 3, 0x0B, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("sta %g5, [%g3 + %g4]"));
    }

    #endregion

    #region STBA (op3=0x15)

    [Test]
    public void STBA_BasicStore()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0x000000AB);
        Execute(MemAlt(3, 0x15, 1, 0x0B, 2));
        Assert.That(_bus.ReadMemory(0x2000), Is.EqualTo(0xAB));
    }

    [Test]
    public void STBA_DisassemblyV8()
    {
        uint instr = MemAlt(5, 0x15, 3, 0x0B, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("stba %g5, [%g3 + %g4]"));
    }

    #endregion

    #region STHA (op3=0x16)

    [Test]
    public void STHA_BasicStore()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0x0000ABCD);
        Execute(MemAlt(3, 0x16, 1, 0x0B, 2));
        Assert.That(_bus.ReadMemory(0x2000), Is.EqualTo(0xAB));
        Assert.That(_bus.ReadMemory(0x2001), Is.EqualTo(0xCD));
    }

    [Test]
    public void STHA_DisassemblyV8()
    {
        uint instr = MemAlt(5, 0x16, 3, 0x0B, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("stha %g5, [%g3 + %g4]"));
    }

    #endregion

    #region LDDA (op3=0x13)

    [Test]
    public void LDDA_LoadsTwoRegisters()
    {
        WriteWord(0x2000, 0x11111111);
        WriteWord(0x2004, 0x22222222);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        Execute(MemAlt(4, 0x13, 1, 0x0B, 2)); // rd=4 → loads g4 and g5
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 4), Is.EqualTo(0x11111111u));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 5), Is.EqualTo(0x22222222u));
    }

    [Test]
    public void LDDA_DisassemblyV8()
    {
        uint instr = MemAlt(4, 0x13, 3, 0x0B, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("ldda [%g3 + %g4], %g4"));
    }

    #endregion

    #region STDA (op3=0x17)

    [Test]
    public void STDA_StoresTwoRegisters()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        RegisterAccess.WriteReg(ref _cpu.State, 4, 0xAAAAAAAA);
        RegisterAccess.WriteReg(ref _cpu.State, 5, 0xBBBBBBBB);
        Execute(MemAlt(4, 0x17, 1, 0x0B, 2));
        Assert.That(ReadWord(0x2000), Is.EqualTo(0xAAAAAAAAu));
        Assert.That(ReadWord(0x2004), Is.EqualTo(0xBBBBBBBBu));
    }

    [Test]
    public void STDA_DisassemblyV8()
    {
        uint instr = MemAlt(4, 0x17, 3, 0x0B, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("stda %g4, [%g3 + %g4]"));
    }

    #endregion

    #region LDSBA (op3=0x19)

    [Test]
    public void LDSBA_SignExtends()
    {
        _bus.WriteMemory(0x2000, 0x80);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        Execute(MemAlt(3, 0x19, 1, 0x0B, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0xFFFFFF80u));
    }

    [Test]
    public void LDSBA_DisassemblyV8()
    {
        uint instr = MemAlt(5, 0x19, 3, 0x0B, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("ldsba [%g3 + %g4], %g5"));
    }

    #endregion

    #region LDSHA (op3=0x1A)

    [Test]
    public void LDSHA_SignExtends()
    {
        _bus.WriteMemory(0x2000, 0x80);
        _bus.WriteMemory(0x2001, 0x00);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        Execute(MemAlt(3, 0x1A, 1, 0x0B, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0xFFFF8000u));
    }

    [Test]
    public void LDSHA_DisassemblyV8()
    {
        uint instr = MemAlt(5, 0x1A, 3, 0x0B, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("ldsha [%g3 + %g4], %g5"));
    }

    #endregion

    #region LDSTUBA (op3=0x1D)

    [Test]
    public void LDSTUBA_AtomicLoadStore()
    {
        _bus.WriteMemory(0x2000, 0x42);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        Execute(MemAlt(3, 0x1D, 1, 0x0B, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0x00000042u));
        Assert.That(_bus.ReadMemory(0x2000), Is.EqualTo(0xFF));
    }

    [Test]
    public void LDSTUBA_DisassemblyV8()
    {
        uint instr = MemAlt(5, 0x1D, 3, 0x0B, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("ldstuba [%g3 + %g4], %g5"));
    }

    #endregion

    #region SWAPA (op3=0x1F, v8+)

    [Test]
    public void SWAPA_ExchangesRegisterAndMemory()
    {
        WriteWord(0x2000, 0xAAAAAAAA);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0xBBBBBBBB);
        Execute(MemAlt(3, 0x1F, 1, 0x0B, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0xAAAAAAAAu));
        Assert.That(ReadWord(0x2000), Is.EqualTo(0xBBBBBBBBu));
    }

    [Test]
    public void SWAPA_DisassemblyV8()
    {
        uint instr = MemAlt(5, 0x1F, 3, 0x0B, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("swapa [%g3 + %g4], %g5"));
    }

    #endregion

    #region ASI propagation — verify ActiveASI is set from instruction encoding

    [Test]
    public void LDA_SetsActiveASI()
    {
        // LDA with ASI=0x20 (MMU bypass) — verify the CPU state gets the ASI value
        WriteWord(0x2000, 0x12345678);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        Execute(MemAlt(3, 0x10, 1, 0x20, 2)); // ASI=0x20
        Assert.That(_cpu.State.ActiveASI, Is.EqualTo(0x20));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0x12345678u));
    }

    [Test]
    public void STA_SetsActiveASI()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0xDEADBEEF);
        Execute(MemAlt(3, 0x14, 1, 0x09, 2)); // ASI=0x09 (supervisor instruction)
        Assert.That(_cpu.State.ActiveASI, Is.EqualTo(0x09));
    }

    [Test]
    public void LDUBA_SetsActiveASI_0x04()
    {
        _bus.WriteMemory(0x2000, 0xAB);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        Execute(MemAlt(3, 0x11, 1, 0x04, 2)); // ASI=0x04 (page map)
        Assert.That(_cpu.State.ActiveASI, Is.EqualTo(0x04));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0xABu));
    }

    [Test]
    public void STBA_SetsActiveASI_0x02()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0x42);
        Execute(MemAlt(3, 0x15, 1, 0x02, 2)); // ASI=0x02 (control space)
        Assert.That(_cpu.State.ActiveASI, Is.EqualTo(0x02));
    }

    #endregion

    #region Alignment traps

    [Test]
    public void LDA_UnalignedAddress_Traps()
    {
        // LDA requires 4-byte alignment
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2001); // misaligned
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        Execute(MemAlt(3, 0x10, 1, 0x0B, 2));
        // TT_MEM_ADDRESS_NOT_ALIGNED = 0x07
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000070u));
    }

    [Test]
    public void STA_UnalignedAddress_Traps()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2003);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0x12345678);
        Execute(MemAlt(3, 0x14, 1, 0x0B, 2));
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000070u));
    }

    [Test]
    public void LDUHA_UnalignedAddress_Traps()
    {
        // LDUHA requires 2-byte alignment
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2001);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        Execute(MemAlt(3, 0x12, 1, 0x0B, 2));
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000070u));
    }

    [Test]
    public void STHA_UnalignedAddress_Traps()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2001);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0xABCD);
        Execute(MemAlt(3, 0x16, 1, 0x0B, 2));
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000070u));
    }

    [Test]
    public void LDDA_UnalignedAddress_Traps()
    {
        // LDDA requires 8-byte alignment
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2004); // 4-aligned but not 8-aligned
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        Execute(MemAlt(4, 0x13, 1, 0x0B, 2));
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000070u));
    }

    [Test]
    public void STDA_UnalignedAddress_Traps()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2004);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        RegisterAccess.WriteReg(ref _cpu.State, 4, 0x11111111);
        RegisterAccess.WriteReg(ref _cpu.State, 5, 0x22222222);
        Execute(MemAlt(4, 0x17, 1, 0x0B, 2));
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000070u));
    }

    [Test]
    public void SWAPA_UnalignedAddress_Traps()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2002);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0xBBBBBBBB);
        Execute(MemAlt(3, 0x1F, 1, 0x0B, 2));
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000070u));
    }

    #endregion

    #region Register+register addressing with non-zero rs2

    [Test]
    public void LDA_RegisterPlusRegister()
    {
        WriteWord(0x3000, 0xCAFEBABE);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0x1000);
        Execute(MemAlt(3, 0x10, 1, 0x0B, 2)); // [%g1 + %g2]
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0xCAFEBABEu));
    }

    [Test]
    public void STA_RegisterPlusRegister()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0x100);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0x12345678);
        Execute(MemAlt(3, 0x14, 1, 0x0B, 2)); // [%g1 + %g2]
        Assert.That(ReadWord(0x2100), Is.EqualTo(0x12345678u));
    }

    [Test]
    public void LDUBA_RegisterPlusRegister()
    {
        _bus.WriteMemory(0x3010, 0xFE);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x3000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0x10);
        Execute(MemAlt(3, 0x11, 1, 0x0B, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0x000000FEu));
    }

    #endregion

    #region LDDA odd-register masking

    [Test]
    public void LDDA_OddRd_MaskedToEven()
    {
        // LDDA with rd=5 (odd) — handler masks to rd=4 (even)
        WriteWord(0x2000, 0x11111111);
        WriteWord(0x2004, 0x22222222);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        Execute(MemAlt(5, 0x13, 1, 0x0B, 2)); // rd=5 → masked to 4
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 4), Is.EqualTo(0x11111111u));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 5), Is.EqualTo(0x22222222u));
    }

    #endregion

    #region STDA odd-register masking

    [Test]
    public void STDA_OddRd_MaskedToEven()
    {
        // STDA with rd=5 (odd) — handler masks to rd=4 (even)
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        RegisterAccess.WriteReg(ref _cpu.State, 4, 0xAAAAAAAA);
        RegisterAccess.WriteReg(ref _cpu.State, 5, 0xBBBBBBBB);
        Execute(MemAlt(5, 0x17, 1, 0x0B, 2)); // rd=5 → masked to 4
        Assert.That(ReadWord(0x2000), Is.EqualTo(0xAAAAAAAAu));
        Assert.That(ReadWord(0x2004), Is.EqualTo(0xBBBBBBBBu));
    }

    #endregion

    #region Privilege trap for all alt-space stores

    [Test]
    public void STBA_UserMode_TrapsPrivileged()
    {
        _cpu.State.PSR &= ~CpuState.PSR_S;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        Execute(MemAlt(3, 0x15, 1, 0x0B, 2));
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000030u));
    }

    [Test]
    public void STHA_UserMode_TrapsPrivileged()
    {
        _cpu.State.PSR &= ~CpuState.PSR_S;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        Execute(MemAlt(3, 0x16, 1, 0x0B, 2));
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000030u));
    }

    [Test]
    public void STDA_UserMode_TrapsPrivileged()
    {
        _cpu.State.PSR &= ~CpuState.PSR_S;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        Execute(MemAlt(4, 0x17, 1, 0x0B, 2));
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000030u));
    }

    [Test]
    public void LDUBA_UserMode_TrapsPrivileged()
    {
        _cpu.State.PSR &= ~CpuState.PSR_S;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        Execute(MemAlt(3, 0x11, 1, 0x0B, 2));
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000030u));
    }

    [Test]
    public void LDUHA_UserMode_TrapsPrivileged()
    {
        _cpu.State.PSR &= ~CpuState.PSR_S;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        Execute(MemAlt(3, 0x12, 1, 0x0B, 2));
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000030u));
    }

    [Test]
    public void LDDA_UserMode_TrapsPrivileged()
    {
        _cpu.State.PSR &= ~CpuState.PSR_S;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        Execute(MemAlt(4, 0x13, 1, 0x0B, 2));
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000030u));
    }

    [Test]
    public void LDSTUBA_UserMode_TrapsPrivileged()
    {
        _cpu.State.PSR &= ~CpuState.PSR_S;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        Execute(MemAlt(3, 0x1D, 1, 0x0B, 2));
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000030u));
    }

    [Test]
    public void SWAPA_UserMode_TrapsPrivileged()
    {
        _cpu.State.PSR &= ~CpuState.PSR_S;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        Execute(MemAlt(3, 0x1F, 1, 0x0B, 2));
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000030u));
    }

    #endregion

    #region v9 naming — alternate space instructions

    [Test]
    public void LDA_DisassemblyV9_Renamed_LDUWA()
    {
        uint instr = MemAlt(5, 0x10, 3, 0x0B, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("lduwa [%g3 + %g4], %g5"));
    }

    [Test]
    public void STA_DisassemblyV9_Renamed_STWA()
    {
        uint instr = MemAlt(5, 0x14, 3, 0x0B, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("stwa %g5, [%g3 + %g4]"));
    }

    #endregion
}
