// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Comprehensive tests for SPARC v9-only instructions.
/// BPcc (op2=0x1), BPr (op2=0x3), MULX (op3=0x09), UDIVX (op3=0x0D),
/// SDIVX (op3=0x2D), POPC (op3=0x2E), MOVcc (op3=0x2C), MOVr (op3=0x2F),
/// CASA (op3=0x3C), PREFETCH (op3=0x2D mem).
///
/// All tests use CpuLevel.STP1030 (v9, UltraSPARC I).
/// Reference: SPARC v9 manual Appendix A.
/// </summary>
[TestFixture]
public class V9InstructionFullTests
{
    private TestBus _bus = null!;
    private SPARCCpu _cpu = null!;

    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(0x100000);
        _cpu = new SPARCCpu(_bus, CpuLevel.STP1030);
        _cpu.State.PC = 0x1000;
        _cpu.State.NPC = 0x1004;
        _cpu.State.PSTATE |= CpuState.PSTATE_PEF | CpuState.PSTATE_PRIV;
        _cpu.State.TBA64 = 0x00040000;
    }

    private void Execute(uint instruction)
    {
        _bus.WriteInstruction(_cpu.State.PC, instruction);
        _cpu.ExecuteOne();
    }

    private static uint F3Reg(int rd, int op3, int rs1, int rs2)
    {
        return (2u << 30) | ((uint)rd << 25) | ((uint)op3 << 19) | ((uint)rs1 << 14) | (uint)rs2;
    }

    private static uint F3Imm(int rd, int op3, int rs1, int simm13)
    {
        return (2u << 30) | ((uint)rd << 25) | ((uint)op3 << 19) | ((uint)rs1 << 14) | (1u << 13) | ((uint)simm13 & 0x1FFFu);
    }

    // BPcc: op=00, a(1), cond(4), op2=001, cc(2), p(1), disp19
    private static uint EncodeBPcc(int cond, int cc, int disp19Words, int annul = 0, int predict = 1)
    {
        return ((uint)annul << 29) | ((uint)cond << 25) | (1u << 22) | ((uint)cc << 20)
               | ((uint)predict << 19) | ((uint)disp19Words & 0x7FFFFu);
    }

    #region BPcc — Branch on Predicted Integer Condition (v9)

    [Test]
    public void BPcc_ICC_BranchTaken()
    {
        _cpu.State.ICC_Z = 1;
        Execute(EncodeBPcc(1, 0, 4)); // bpe %icc, +16
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BPcc_ICC_BranchNotTaken()
    {
        _cpu.State.ICC_Z = 0;
        Execute(EncodeBPcc(1, 0, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void BPcc_XCC_BranchTaken()
    {
        // v9 XCC condition codes are in CCR bits [7:4], NOT in ICC_Z
        _cpu.State.CCR = CpuState.CCR_XCC_Z; // set XCC.Z bit
        Execute(EncodeBPcc(1, 2, 4)); // bpe %xcc, +16
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BPcc_XCC_BranchNotTaken()
    {
        _cpu.State.CCR = 0; // no XCC flags set
        Execute(EncodeBPcc(1, 2, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void BPcc_DisassemblyV9()
    {
        uint instr = EncodeBPcc(8, 0, 4); // bpa %icc
        string result = InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030);
        Assert.That(result, Does.StartWith("bpba"));
        Assert.That(result, Does.Contain("%icc"));
    }

    [Test]
    public void BPcc_XCC_DisassemblyV9()
    {
        uint instr = EncodeBPcc(1, 2, 4); // bpe %xcc
        string result = InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030);
        Assert.That(result, Does.Contain("%xcc"));
    }

    #endregion

    #region POPC — Population Count (op3=0x2E)

    [Test]
    public void POPC_CountBits()
    {
        // POPC %g1, %g2: op=10, rd=2, op3=101110, rs1=0, i=0, rs2=1
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 0x0000000F); // 4 bits set
        Execute(F3Reg(2, 0x2E, 0, 1));
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 2), Is.EqualTo(4UL));
    }

    [Test]
    public void POPC_AllOnes()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 0xFFFFFFFF);
        Execute(F3Reg(2, 0x2E, 0, 1));
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 2), Is.EqualTo(32UL));
    }

    [Test]
    public void POPC_Immediate()
    {
        // POPC 7, %g2: op=10, rd=2, op3=101110, rs1=0, i=1, simm13=7
        Execute(F3Imm(2, 0x2E, 0, 7)); // 7 = 0b111 = 3 bits
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 2), Is.EqualTo(3UL));
    }

    [Test]
    public void POPC_DisassemblyV9()
    {
        uint instr = F3Reg(5, 0x2E, 0, 3);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("popc %g3, %g5"));
    }

    #endregion

    #region MOVcc — Conditional Move on Integer Condition (op3=0x2C)

    [Test]
    public void MOVcc_ICC_Taken()
    {
        _cpu.State.ICC_Z = 1;
        RegisterAccess.WriteReg64(ref _cpu.State, 3, 0);
        // MOVcc: op=10, rd=3, op3=101100, cc2=0, cond=0001(equal), i=1, cc1:cc0=00(%icc), simm11=42
        // Matches working V9Tests encoding: immediate mode with i=1
        uint instr = (2u << 30) | (3u << 25) | (0x2Cu << 19)
            | (0u << 18) | (1u << 14) | (1u << 13) | (0u << 11) | 42u;
        Execute(instr);
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 3), Is.EqualTo(42UL));
    }

    [Test]
    public void MOVcc_ICC_NotTaken()
    {
        _cpu.State.ICC_Z = 0;
        RegisterAccess.WriteReg64(ref _cpu.State, 3, 99);
        uint instr = (2u << 30) | (3u << 25) | (0x2Cu << 19)
            | (0u << 18) | (1u << 14) | (1u << 13) | (0u << 11) | 42u;
        Execute(instr);
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 3), Is.EqualTo(99UL), "Not taken — rd unchanged");
    }

    [Test]
    public void MOVcc_DisassemblyV9()
    {
        uint instr = (2u << 30) | (5u << 25) | (0x2Cu << 19) | (0u << 18) | (8u << 14) | (0u << 12) | (0u << 11) | 3u;
        string result = InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030);
        Assert.That(result, Does.Contain("mov"));
        Assert.That(result, Does.Contain("%icc"));
    }

    #endregion

    #region MOVr — Conditional Move on Register (op3=0x2F)

    [Test]
    public void MOVr_BRZ_Taken()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 0); // rs1=0 → brz met
        RegisterAccess.WriteReg64(ref _cpu.State, 3, 0);
        // MOVr: op=10, rd=3, op3=101111, rs1=1, i=1, rcond=001(z), simm10=77
        // Matches working V9Tests encoding: immediate mode
        uint instr = (2u << 30) | (3u << 25) | (0x2Fu << 19)
            | (1u << 14) | (1u << 13) | (1u << 10) | 77u;
        Execute(instr);
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 3), Is.EqualTo(77UL));
    }

    [Test]
    public void MOVr_BRZ_NotTaken()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 5); // rs1!=0 → brz not met
        RegisterAccess.WriteReg64(ref _cpu.State, 3, 99);
        uint instr = (2u << 30) | (3u << 25) | (0x2Fu << 19)
            | (1u << 14) | (1u << 13) | (1u << 10) | 77u;
        Execute(instr);
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 3), Is.EqualTo(99UL));
    }

    [Test]
    public void MOVr_DisassemblyV9()
    {
        uint instr = (2u << 30) | (3u << 25) | (0x2Fu << 19) | (1u << 14) | (1u << 10) | 2u;
        string result = InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030);
        Assert.That(result, Does.Contain("movrz"));
    }

    #endregion

    #region CASA — Compare and Swap (op3=0x3C, memory op)

    [Test]
    public void CASA_Match_Swaps()
    {
        _bus.WriteMemory32(0x2000, 0xAAAAAAAA);
        // Use WriteReg (32-bit) — matches working V9Tests pattern
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0xAAAAAAAA);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0xBBBBBBBB);
        // CASA [%g1] ASI, %g2, %g3: op=11, rd=3, op3=111100, rs1=1, i=0, asi=0x80, rs2=2
        uint instr = (3u << 30) | (3u << 25) | (0x3Cu << 19) | (1u << 14) | (0x80u << 5) | 2u;
        Execute(instr);
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0xAAAAAAAAu));
        Assert.That(_bus.ReadMemory32(0x2000), Is.EqualTo(0xBBBBBBBBu));
    }

    [Test]
    public void CASA_NoMatch_NoSwap()
    {
        _bus.WriteMemory32(0x2000, 0xAAAAAAAA);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0xCCCCCCCC); // doesn't match
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0xBBBBBBBB);
        uint instr = (3u << 30) | (3u << 25) | (0x3Cu << 19) | (1u << 14) | (0x80u << 5) | 2u;
        Execute(instr);
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0xAAAAAAAAu));
        Assert.That(_bus.ReadMemory32(0x2000), Is.EqualTo(0xAAAAAAAAu));
    }

    [Test]
    public void CASA_DisassemblyV9()
    {
        uint instr = (3u << 30) | (5u << 25) | (0x3Cu << 19) | (3u << 14) | (0x80u << 5) | 4u;
        string result = InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030);
        Assert.That(result, Does.Contain("casa"));
    }

    #endregion

    #region PREFETCH (op3=0x2D, memory op) — NOP in emulation

    [Test]
    public void PREFETCH_DoesNotCrash()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 0x2000);
        uint instr = (3u << 30) | (0u << 25) | (0x2Du << 19) | (1u << 14) | (1u << 13);
        Execute(instr);
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u));
    }

    [Test]
    public void PREFETCH_DisassemblyV9()
    {
        uint instr = (3u << 30) | (0u << 25) | (0x2Du << 19) | (3u << 14) | (1u << 13) | 0x10u;
        string result = InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030);
        Assert.That(result, Does.Contain("prefetch"));
    }

    #endregion

    #region LDX / STX — 64-bit load/store (v9)

    // Memory helpers for v9 (op=11)
    private static uint MemImm(int rd, int op3, int rs1, int simm13)
    {
        return (3u << 30) | ((uint)rd << 25) | ((uint)op3 << 19)
             | ((uint)rs1 << 14) | (1u << 13) | ((uint)simm13 & 0x1FFFu);
    }

    [Test]
    public void LDX_Load64Bit()
    {
        // Write 8 bytes at 0x2000 (big-endian)
        _bus.WriteMemory32(0x2000, 0xDEADBEEF);
        _bus.WriteMemory32(0x2004, 0xCAFEBABE);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(MemImm(2, 0x0B, 1, 0)); // LDX [%g1], %g2
        ulong result = RegisterAccess.ReadReg64(ref _cpu.State, 2);
        Assert.That(result, Is.EqualTo(0xDEADBEEFCAFEBABEUL));
    }

    [Test]
    public void LDX_WithOffset()
    {
        _bus.WriteMemory32(0x2010, 0x11111111);
        _bus.WriteMemory32(0x2014, 0x22222222);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(MemImm(2, 0x0B, 1, 0x10)); // LDX [%g1 + 0x10], %g2
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 2), Is.EqualTo(0x1111111122222222UL));
    }

    [Test]
    public void STX_Store64Bit()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 2, 0xAAAABBBBCCCCDDDDUL);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(MemImm(2, 0x0E, 1, 0)); // STX %g2, [%g1]
        Assert.That(_bus.ReadMemory32(0x2000), Is.EqualTo(0xAAAABBBBu));
        Assert.That(_bus.ReadMemory32(0x2004), Is.EqualTo(0xCCCCDDDDu));
    }

    [Test]
    public void STX_WithOffset()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 2, 0x1234567890ABCDEFul);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(MemImm(2, 0x0E, 1, 0x10)); // STX %g2, [%g1 + 0x10]
        Assert.That(_bus.ReadMemory32(0x2010), Is.EqualTo(0x12345678u));
        Assert.That(_bus.ReadMemory32(0x2014), Is.EqualTo(0x90ABCDEFu));
    }

    [Test]
    public void BPcc_BA_AlwaysTaken()
    {
        Execute(EncodeBPcc(8, 0, 4)); // bpa %icc, +16
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    #endregion

    #region v9 disassembly for v9-only ALU instructions

    [Test]
    public void MULX_DisassemblyV9()
    {
        uint instr = F3Reg(5, 0x09, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("mulx %g3, %g4, %g5"));
    }

    [Test]
    public void UDIVX_DisassemblyV9()
    {
        uint instr = F3Reg(5, 0x0D, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("udivx %g3, %g4, %g5"));
    }

    [Test]
    public void SDIVX_DisassemblyV9()
    {
        uint instr = F3Reg(5, 0x2D, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("sdivx %g3, %g4, %g5"));
    }

    [Test]
    public void MULX_DisassemblyV8_IsIllegal()
    {
        uint instr = F3Reg(5, 0x09, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Does.StartWith(".word"));
    }

    #endregion

    #region BPr — Branch on Register Value (op2=0x3)

    // BPr encoding: op=00, a(1), 0, rcond(3), op2=011, d16hi(2), p(1), rs1(5), d16lo(10)
    // Target = PC + sign_ext(d16hi:d16lo) << 2
    private static uint EncodeBPr(int rcond, int rs1, int d16, int annul = 0, int predict = 1)
    {
        int d16hi = (d16 >> 14) & 0x3;
        int d16lo = d16 & 0x3FFF;
        return ((uint)annul << 29) | ((uint)rcond << 25) | (3u << 22)
               | ((uint)d16hi << 20) | ((uint)predict << 19) | ((uint)rs1 << 14) | ((uint)d16lo & 0x3FFFu);
    }

    [Test]
    public void BPr_BRZ_Taken()
    {
        // brz %g1, +16 — branch if g1 == 0
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 0);
        Execute(EncodeBPr(1, 1, 4)); // rcond=1(BRZ), rs1=1, d16=4 words
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BPr_BRZ_NotTaken()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 42);
        Execute(EncodeBPr(1, 1, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void BPr_BRNZ_Taken()
    {
        // brnz %g1, +16 — branch if g1 != 0
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 1);
        Execute(EncodeBPr(5, 1, 4)); // rcond=5(BRNZ)
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BPr_BRNZ_NotTaken()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 0);
        Execute(EncodeBPr(5, 1, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void BPr_BRLZ_Taken()
    {
        // brlz %g1, +16 — branch if g1 < 0
        RegisterAccess.WriteReg64(ref _cpu.State, 1, unchecked((ulong)-5L));
        Execute(EncodeBPr(3, 1, 4)); // rcond=3(BRLZ)
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BPr_BRLZ_NotTaken_Positive()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 5);
        Execute(EncodeBPr(3, 1, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void BPr_BRLZ_NotTaken_Zero()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 0);
        Execute(EncodeBPr(3, 1, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void BPr_BRLEZ_Taken_Zero()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 0);
        Execute(EncodeBPr(2, 1, 4)); // rcond=2(BRLEZ)
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BPr_BRLEZ_Taken_Negative()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, unchecked((ulong)-1L));
        Execute(EncodeBPr(2, 1, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BPr_BRGZ_Taken()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 100);
        Execute(EncodeBPr(6, 1, 4)); // rcond=6(BRGZ)
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BPr_BRGZ_NotTaken_Zero()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 0);
        Execute(EncodeBPr(6, 1, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void BPr_BRGEZ_Taken_Zero()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 0);
        Execute(EncodeBPr(7, 1, 4)); // rcond=7(BRGEZ)
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BPr_BRGEZ_Taken_Positive()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 42);
        Execute(EncodeBPr(7, 1, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BPr_Annul_NotTaken()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 42); // not zero → BRZ not taken
        Execute(EncodeBPr(1, 1, 4, annul: 1));
        Assert.That(_cpu.State.Annulled, Is.EqualTo(1));
    }

    #endregion

    #region MOVcc — Additional conditions

    [Test]
    public void MOVcc_BNE_Taken()
    {
        _cpu.State.ICC_Z = 0; // NE condition: Z=0
        RegisterAccess.WriteReg64(ref _cpu.State, 3, 0);
        // cond=9(NE), cc=0(%icc), i=1, simm11=99
        uint instr = (2u << 30) | (3u << 25) | (0x2Cu << 19)
            | (0u << 18) | (9u << 14) | (1u << 13) | (0u << 11) | 99u;
        Execute(instr);
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 3), Is.EqualTo(99UL));
    }

    [Test]
    public void MOVcc_BCS_Taken()
    {
        _cpu.State.ICC_C = 1; // CS condition: C=1
        RegisterAccess.WriteReg64(ref _cpu.State, 3, 0);
        // cond=5(CS), cc=0(%icc), i=1, simm11=55
        uint instr = (2u << 30) | (3u << 25) | (0x2Cu << 19)
            | (0u << 18) | (5u << 14) | (1u << 13) | (0u << 11) | 55u;
        Execute(instr);
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 3), Is.EqualTo(55UL));
    }

    [Test]
    public void MOVcc_BCS_NotTaken()
    {
        _cpu.State.ICC_C = 0; // CS condition: C=0 → not taken
        RegisterAccess.WriteReg64(ref _cpu.State, 3, 77);
        uint instr = (2u << 30) | (3u << 25) | (0x2Cu << 19)
            | (0u << 18) | (5u << 14) | (1u << 13) | (0u << 11) | 55u;
        Execute(instr);
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 3), Is.EqualTo(77UL));
    }

    [Test]
    public void MOVcc_BA_AlwaysMoves()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 3, 0);
        // cond=8(always), cc=0(%icc), i=1, simm11=123
        uint instr = (2u << 30) | (3u << 25) | (0x2Cu << 19)
            | (0u << 18) | (8u << 14) | (1u << 13) | (0u << 11) | 123u;
        Execute(instr);
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 3), Is.EqualTo(123UL));
    }

    [Test]
    public void MOVcc_XCC_Taken()
    {
        _cpu.State.CCR = CpuState.CCR_XCC_Z; // set XCC.Z
        RegisterAccess.WriteReg64(ref _cpu.State, 3, 0);
        // cond=1(BE), XCC: cc2=0, cc1:cc0=10 → cc=(0<<2)|2=2 → XCC
        // bit 18=cc2=0, bits 11:10=cc10=2, i=1, simm11=42
        uint instr = (2u << 30) | (3u << 25) | (0x2Cu << 19)
            | (0u << 18) | (1u << 14) | (1u << 13) | (2u << 11) | 42u;
        Execute(instr);
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 3), Is.EqualTo(42UL));
    }

    #endregion

    #region MOVr — Additional conditions

    [Test]
    public void MOVr_BRNZ_Taken()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 42); // non-zero → BRNZ met
        RegisterAccess.WriteReg64(ref _cpu.State, 3, 0);
        // rcond=5(BRNZ), i=1, simm10=99
        uint instr = (2u << 30) | (3u << 25) | (0x2Fu << 19)
            | (1u << 14) | (1u << 13) | (5u << 10) | 99u;
        Execute(instr);
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 3), Is.EqualTo(99UL));
    }

    [Test]
    public void MOVr_BRLEZ_Taken()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 0); // zero → BRLEZ met
        RegisterAccess.WriteReg64(ref _cpu.State, 3, 0);
        // rcond=2(BRLEZ), i=1, simm10=55
        uint instr = (2u << 30) | (3u << 25) | (0x2Fu << 19)
            | (1u << 14) | (1u << 13) | (2u << 10) | 55u;
        Execute(instr);
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 3), Is.EqualTo(55UL));
    }

    [Test]
    public void MOVr_BRGZ_Taken()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 100); // positive → BRGZ met
        RegisterAccess.WriteReg64(ref _cpu.State, 3, 0);
        // rcond=6(BRGZ), i=1, simm10=77
        uint instr = (2u << 30) | (3u << 25) | (0x2Fu << 19)
            | (1u << 14) | (1u << 13) | (6u << 10) | 77u;
        Execute(instr);
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 3), Is.EqualTo(77UL));
    }

    [Test]
    public void MOVr_BRGZ_NotTaken_Negative()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, unchecked((ulong)-1L)); // negative → BRGZ not met
        RegisterAccess.WriteReg64(ref _cpu.State, 3, 88);
        uint instr = (2u << 30) | (3u << 25) | (0x2Fu << 19)
            | (1u << 14) | (1u << 13) | (6u << 10) | 77u;
        Execute(instr);
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 3), Is.EqualTo(88UL));
    }

    [Test]
    public void MOVr_BRGEZ_Taken_Zero()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 0); // zero → BRGEZ met
        RegisterAccess.WriteReg64(ref _cpu.State, 3, 0);
        // rcond=7(BRGEZ), i=1, simm10=33
        uint instr = (2u << 30) | (3u << 25) | (0x2Fu << 19)
            | (1u << 14) | (1u << 13) | (7u << 10) | 33u;
        Execute(instr);
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 3), Is.EqualTo(33UL));
    }

    #endregion

    #region SLLX / SRLX / SRAX — 64-bit shifts (v9)

    // SLLX/SRLX/SRAX use same op3 as SLL/SRL/SRA but with x-bit (bit 12) = 1
    // and 6-bit shift count in bits [5:0]. Use i=1 for immediate shift count.
    // Encoding: op=10, rd, op3, rs1, i=1, x=1(bit12), shcnt[5:0]

    [Test]
    public void SLLX_64BitShift()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 1);
        // SLLX %g1, 32, %g2: op=10, rd=2, op3=100101, rs1=1, i=1(bit13), x=1(bit12), shcnt=32
        uint instr = (2u << 30) | (2u << 25) | (0x25u << 19) | (1u << 14) | (1u << 13) | (1u << 12) | 32u;
        Execute(instr);
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 2), Is.EqualTo(0x100000000UL));
    }

    [Test]
    public void SRLX_64BitShift()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 0x100000000UL);
        uint instr = (2u << 30) | (2u << 25) | (0x26u << 19) | (1u << 14) | (1u << 13) | (1u << 12) | 32u;
        Execute(instr);
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 2), Is.EqualTo(1UL));
    }

    [Test]
    public void SRAX_64BitShift_SignExtends()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 0x8000000000000000UL); // negative
        uint instr = (2u << 30) | (2u << 25) | (0x27u << 19) | (1u << 14) | (1u << 13) | (1u << 12) | 32u;
        Execute(instr);
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 2), Is.EqualTo(0xFFFFFFFF80000000UL));
    }

    #endregion
}
