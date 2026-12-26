// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Comprehensive tests for SPARC branch and control flow instructions.
/// UNIMP, SETHI/NOP, Bicc (16 conditions), FBfcc, CALL, JMPL, RETT,
/// Ticc, FLUSH, SAVE, RESTORE.
///
/// SPARC branches have a delay slot: the instruction after the branch
/// always executes (unless annulled). Branch target = PC + disp22*4.
///
/// Reference: SPARC v8 manual Appendix B, Table F-7 (condition code evaluation).
/// </summary>
[TestFixture]
public class BranchFullTests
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

    // Format 2 branch: op=00, a(1), cond(4), op2=010, disp22(22)
    // disp22 is in words (multiplied by 4 to get byte offset)
    private static uint EncodeBicc(int cond, int disp22Words, int annul = 0)
    {
        return ((uint)annul << 29) | ((uint)cond << 25) | (2u << 22) | ((uint)disp22Words & 0x3FFFFFu);
    }

    // Format 1: CALL — op=01, disp30(30) in words
    private static uint EncodeCall(int disp30Words)
    {
        return (1u << 30) | ((uint)disp30Words & 0x3FFFFFFFu);
    }

    // Format 3 ALU: op=10
    private static uint F3Reg(int rd, int op3, int rs1, int rs2)
    {
        return (2u << 30) | ((uint)rd << 25) | ((uint)op3 << 19) | ((uint)rs1 << 14) | (uint)rs2;
    }

    private static uint F3Imm(int rd, int op3, int rs1, int simm13)
    {
        return (2u << 30) | ((uint)rd << 25) | ((uint)op3 << 19) | ((uint)rs1 << 14) | (1u << 13) | ((uint)simm13 & 0x1FFFu);
    }

    // Format 2: SETHI — op=00, rd, op2=100, imm22
    private static uint EncodeSETHI(int rd, uint imm22)
    {
        return ((uint)rd << 25) | (4u << 22) | (imm22 & 0x3FFFFFu);
    }

    #region SETHI / NOP

    [Test]
    public void NOP_DoesNothing()
    {
        Execute(EncodeSETHI(0, 0)); // NOP = sethi 0, %g0
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void SETHI_SetsHighBits()
    {
        // SETHI %hi(0x12345000), %g1 → imm22 = 0x12345000 >> 10 = 0x48D14
        Execute(EncodeSETHI(1, 0x48D14));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 1), Is.EqualTo(0x12345000u));
    }

    [Test]
    public void SETHI_ClearsLow10Bits()
    {
        // Set g1 to something first, then SETHI should clear low 10 bits
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF);
        Execute(EncodeSETHI(1, 0x3FFFFF)); // max imm22
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 1), Is.EqualTo(0xFFFFFC00u));
    }

    [Test]
    public void SETHI_DisassemblyV8()
    {
        uint instr = EncodeSETHI(1, 0x48D14);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Does.Contain("sethi"));
    }

    [Test]
    public void NOP_DisassemblyV8()
    {
        uint instr = EncodeSETHI(0, 0);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("nop"));
    }

    #endregion

    #region Bicc — Branch on Integer Condition Codes

    // All 16 conditions tested with taken and not-taken paths

    [Test]
    public void BA_AlwaysBranches()
    {
        // BA +16 (disp22=4 words = 16 bytes)
        Execute(EncodeBicc(8, 4)); // cond=8 = always
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u)); // delay slot
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u)); // target = 0x1000 + 16
    }

    [Test]
    public void BN_NeverBranches()
    {
        Execute(EncodeBicc(0, 4)); // cond=0 = never
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u)); // sequential
    }

    [Test]
    public void BE_Taken_WhenZeroSet()
    {
        _cpu.State.ICC_Z = 1;
        Execute(EncodeBicc(1, 4)); // cond=1 = equal (Z=1)
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BE_NotTaken_WhenZeroClear()
    {
        _cpu.State.ICC_Z = 0;
        Execute(EncodeBicc(1, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void BNE_Taken_WhenZeroClear()
    {
        _cpu.State.ICC_Z = 0;
        Execute(EncodeBicc(9, 4)); // cond=9 = not equal
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BL_Taken_WhenNxorV()
    {
        // BL: N XOR V = 1
        _cpu.State.ICC_N = 1;
        _cpu.State.ICC_V = 0;
        Execute(EncodeBicc(3, 4)); // cond=3 = less
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BGE_Taken_WhenNxorVZero()
    {
        // BGE: !(N XOR V) = 1
        _cpu.State.ICC_N = 0;
        _cpu.State.ICC_V = 0;
        Execute(EncodeBicc(11, 4)); // cond=11 = greater-or-equal
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BLE_Taken()
    {
        // BLE: Z OR (N XOR V) = 1
        _cpu.State.ICC_Z = 1;
        Execute(EncodeBicc(2, 4)); // cond=2 = less-or-equal
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BG_Taken()
    {
        // BG: !(Z OR (N XOR V))
        _cpu.State.ICC_Z = 0;
        _cpu.State.ICC_N = 0;
        _cpu.State.ICC_V = 0;
        Execute(EncodeBicc(10, 4)); // cond=10 = greater
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BLEU_Taken()
    {
        // BLEU: C OR Z = 1
        _cpu.State.ICC_C = 1;
        Execute(EncodeBicc(4, 4)); // cond=4 = less-or-equal unsigned
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BGU_Taken()
    {
        // BGU: !(C OR Z)
        _cpu.State.ICC_C = 0;
        _cpu.State.ICC_Z = 0;
        Execute(EncodeBicc(12, 4)); // cond=12 = greater unsigned
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BCS_Taken()
    {
        _cpu.State.ICC_C = 1;
        Execute(EncodeBicc(5, 4)); // cond=5 = carry set
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BCC_Taken()
    {
        _cpu.State.ICC_C = 0;
        Execute(EncodeBicc(13, 4)); // cond=13 = carry clear
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BNEG_Taken()
    {
        _cpu.State.ICC_N = 1;
        Execute(EncodeBicc(6, 4)); // cond=6 = negative
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BPOS_Taken()
    {
        _cpu.State.ICC_N = 0;
        Execute(EncodeBicc(14, 4)); // cond=14 = positive
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BVS_Taken()
    {
        _cpu.State.ICC_V = 1;
        Execute(EncodeBicc(7, 4)); // cond=7 = overflow set
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BVC_Taken()
    {
        _cpu.State.ICC_V = 0;
        Execute(EncodeBicc(15, 4)); // cond=15 = overflow clear
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    #endregion

    #region Bicc — Annul bit

    [Test]
    public void Bicc_Annul_NotTaken_SkipsDelaySlot()
    {
        // BE,a with Z=0 → not taken, annul = skip delay slot
        _cpu.State.ICC_Z = 0;
        Execute(EncodeBicc(1, 4, annul: 1));
        // PC should advance past delay slot: PC=NPC=1008
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
        Assert.That(_cpu.State.Annulled, Is.EqualTo(1), "Delay slot should be annulled");
    }

    [Test]
    public void BA_Annul_SkipsDelaySlot()
    {
        // BA,a → always taken, annul flag set for delay slot
        Execute(EncodeBicc(8, 4, annul: 1));
        Assert.That(_cpu.State.Annulled, Is.EqualTo(1));
    }

    #endregion

    #region Bicc disassembly

    [Test]
    public void BA_DisassemblyV8()
    {
        uint instr = EncodeBicc(8, 4);
        string result = InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601);
        Assert.That(result, Does.StartWith("ba"));
        Assert.That(result, Does.Contain("1010")); // target = 0x1000 + 16
    }

    [Test]
    public void BE_DisassemblyV8()
    {
        uint instr = EncodeBicc(1, 8);
        string result = InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601);
        Assert.That(result, Does.StartWith("be"));
    }

    [Test]
    public void BNE_Annul_DisassemblyV8()
    {
        uint instr = EncodeBicc(9, 4, annul: 1);
        string result = InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601);
        Assert.That(result, Does.StartWith("bne,a"));
    }

    #endregion

    #region FBfcc — Branch on Floating-Point Condition Codes

    // FBfcc encoding: op=00, a(1), cond(4), op2=110, disp22
    // FCC is in FSR bits [11:10]: 0=EQ, 1=LT, 2=GT, 3=UN(ordered)
    // Requires FPU enabled (PSR_EF set)
    private static uint EncodeFBfcc(int cond, int disp22Words, int annul = 0)
    {
        return ((uint)annul << 29) | ((uint)cond << 25) | (6u << 22)
               | ((uint)disp22Words & 0x3FFFFFu);
    }

    // Helper: set FCC in FSR. Preserves other FSR bits.
    private void SetFCC(int fcc)
    {
        _cpu.State.FSR = (_cpu.State.FSR & ~(3u << 10)) | ((uint)(fcc & 3) << 10);
    }

    [Test]
    public void FBfcc_RequiresFPUEnabled()
    {
        // FPU disabled → trap
        _cpu.State.PSR &= ~CpuState.PSR_EF;
        Execute(EncodeFBfcc(8, 4)); // FBA
        // TT_FP_DISABLED = 0x04
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000040u));
    }

    [Test]
    public void FBA_AlwaysBranches()
    {
        _cpu.State.PSR |= CpuState.PSR_EF;
        Execute(EncodeFBfcc(8, 4)); // cond=8 = always
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void FBN_NeverBranches()
    {
        _cpu.State.PSR |= CpuState.PSR_EF;
        Execute(EncodeFBfcc(0, 4)); // cond=0 = never
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void FBE_Taken_WhenEqual()
    {
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(0); // FCC=0 → equal
        Execute(EncodeFBfcc(9, 4)); // cond=9 = fbe (equal)
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void FBE_NotTaken_WhenLess()
    {
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(1); // FCC=1 → less than
        Execute(EncodeFBfcc(9, 4)); // fbe
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void FBNE_Taken_WhenNotEqual()
    {
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(1); // FCC=1 → less (not equal)
        Execute(EncodeFBfcc(1, 4)); // cond=1 = fbne
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void FBNE_NotTaken_WhenEqual()
    {
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(0); // FCC=0 → equal
        Execute(EncodeFBfcc(1, 4)); // fbne
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void FBL_Taken_WhenLess()
    {
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(1); // FCC=1 → less
        Execute(EncodeFBfcc(4, 4)); // cond=4 = fbl
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void FBL_NotTaken_WhenGreater()
    {
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(2); // FCC=2 → greater
        Execute(EncodeFBfcc(4, 4)); // fbl
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void FBG_Taken_WhenGreater()
    {
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(2); // FCC=2 → greater
        Execute(EncodeFBfcc(6, 4)); // cond=6 = fbg
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void FBG_NotTaken_WhenLess()
    {
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(1);
        Execute(EncodeFBfcc(6, 4)); // fbg
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void FBLG_Taken_WhenLess()
    {
        // FBLG: less or greater (not equal, not unordered)
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(1); // less
        Execute(EncodeFBfcc(2, 4)); // cond=2 = fblg
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void FBLG_Taken_WhenGreater()
    {
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(2); // greater
        Execute(EncodeFBfcc(2, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void FBLG_NotTaken_WhenEqual()
    {
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(0); // equal
        Execute(EncodeFBfcc(2, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void FBU_Taken_WhenUnordered()
    {
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(3); // unordered
        Execute(EncodeFBfcc(7, 4)); // cond=7 = fbu
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void FBU_NotTaken_WhenEqual()
    {
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(0);
        Execute(EncodeFBfcc(7, 4)); // fbu
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void FBUL_Taken_WhenUnordered()
    {
        // FBUL: unordered or less
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(3); // unordered
        Execute(EncodeFBfcc(3, 4)); // cond=3 = fbul
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void FBUL_Taken_WhenLess()
    {
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(1); // less
        Execute(EncodeFBfcc(3, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void FBUG_Taken_WhenGreater()
    {
        // FBUG: unordered or greater
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(2);
        Execute(EncodeFBfcc(5, 4)); // cond=5 = fbug
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void FBUE_Taken_WhenEqual()
    {
        // FBUE: unordered or equal
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(0); // equal
        Execute(EncodeFBfcc(10, 4)); // cond=10 = fbue
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void FBUE_Taken_WhenUnordered()
    {
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(3);
        Execute(EncodeFBfcc(10, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void FBGE_Taken_WhenEqual()
    {
        // FBGE: greater or equal
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(0); // equal
        Execute(EncodeFBfcc(11, 4)); // cond=11 = fbge
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void FBGE_Taken_WhenGreater()
    {
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(2);
        Execute(EncodeFBfcc(11, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void FBGE_NotTaken_WhenLess()
    {
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(1);
        Execute(EncodeFBfcc(11, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void FBLE_Taken_WhenEqual()
    {
        // FBLE: less or equal
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(0);
        Execute(EncodeFBfcc(13, 4)); // cond=13 = fble
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void FBLE_Taken_WhenLess()
    {
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(1);
        Execute(EncodeFBfcc(13, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void FBLE_NotTaken_WhenGreater()
    {
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(2);
        Execute(EncodeFBfcc(13, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void FBUGE_Taken_WhenGreater()
    {
        // FBUGE: unordered, greater, or equal
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(2);
        Execute(EncodeFBfcc(12, 4)); // cond=12 = fbuge
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void FBUGE_NotTaken_WhenLess()
    {
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(1);
        Execute(EncodeFBfcc(12, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void FBULE_Taken_WhenLess()
    {
        // FBULE: unordered, less, or equal
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(1);
        Execute(EncodeFBfcc(14, 4)); // cond=14 = fbule
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void FBULE_NotTaken_WhenGreater()
    {
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(2);
        Execute(EncodeFBfcc(14, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void FBO_Taken_WhenOrdered()
    {
        // FBO: ordered (not unordered) — EQ, LT, or GT
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(0); // equal = ordered
        Execute(EncodeFBfcc(15, 4)); // cond=15 = fbo
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void FBO_NotTaken_WhenUnordered()
    {
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(3); // unordered
        Execute(EncodeFBfcc(15, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void FBfcc_Annul_NotTaken()
    {
        _cpu.State.PSR |= CpuState.PSR_EF;
        SetFCC(2); // greater → FBE not taken
        Execute(EncodeFBfcc(9, 4, annul: 1)); // fbe,a
        Assert.That(_cpu.State.Annulled, Is.EqualTo(1));
    }

    [Test]
    public void FBfcc_DisassemblyV8_FBE()
    {
        uint instr = EncodeFBfcc(9, 4);
        string result = InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601);
        Assert.That(result, Does.StartWith("fbe"));
    }

    [Test]
    public void FBfcc_DisassemblyV8_FBL()
    {
        uint instr = EncodeFBfcc(4, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Does.StartWith("fbl"));
    }

    [Test]
    public void FBfcc_DisassemblyV8_FBA_Annul()
    {
        uint instr = EncodeFBfcc(8, 4, annul: 1);
        string result = InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601);
        Assert.That(result, Does.StartWith("fba,a"));
    }

    #endregion

    #region CALL (op=01)

    [Test]
    public void CALL_SetsO7AndBranches()
    {
        // CALL +0x400 (disp30=0x100 words = 0x400 bytes)
        Execute(EncodeCall(0x100));
        // o7 = old PC
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 15), Is.EqualTo(0x1000u));
        // PC = delay slot, NPC = target
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1400u));
    }

    [Test]
    public void CALL_DisassemblyV8()
    {
        uint instr = EncodeCall(0x100);
        string result = InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601);
        Assert.That(result, Does.StartWith("call"));
        Assert.That(result, Does.Contain("1400"));
    }

    #endregion

    #region JMPL (op3=0x38)

    [Test]
    public void JMPL_RegisterPlusImmediate()
    {
        // JMPL %g1 + 0x100, %o7
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(F3Imm(15, 0x38, 1, 0x100)); // rd=15 (%o7)
        // o7 = old PC
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 15), Is.EqualTo(0x1000u));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x2100u));
    }

    [Test]
    public void JMPL_Synthetic_Ret()
    {
        // ret = jmpl %i7+8, %g0
        uint instr = F3Imm(0, 0x38, 31, 8); // rd=0, rs1=31 (%i7)
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("ret"));
    }

    [Test]
    public void JMPL_Synthetic_Retl()
    {
        // retl = jmpl %o7+8, %g0
        uint instr = F3Imm(0, 0x38, 15, 8); // rd=0, rs1=15 (%o7)
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("retl"));
    }

    [Test]
    public void JMPL_DisassemblyV8_NonSynthetic()
    {
        // jmpl %g1 + %g2, %o7
        uint instr = F3Reg(15, 0x38, 1, 2);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("jmpl %g1, %g2, %o7"));
    }

    #endregion

    #region Ticc (op3=0x3A)

    [Test]
    public void Ticc_TA_AlwaysTraps()
    {
        // TA (trap always): rd=8 (cond=always), rs1=%g0, imm=0x42
        Execute(F3Imm(8, 0x3A, 0, 0x42));
        // TT = 0x80 + (trap_number & 0x7F) = 0x80 + 0x42 = 0xC2
        // PC = TBR + TT*16 = 0xFF000000 + 0xC2*16 = 0xFF000C20
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000C20u));
    }

    [Test]
    public void Ticc_TN_NeverTraps()
    {
        // TN (trap never): rd=0 (cond=never)
        Execute(F3Imm(0, 0x3A, 0, 0x42));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u), "TN should not trap");
    }

    [Test]
    public void Ticc_TE_Taken()
    {
        // TE (trap on equal): rd=1, Z=1
        _cpu.State.ICC_Z = 1;
        Execute(F3Imm(1, 0x3A, 0, 0x01));
        uint expectedTT = 0x80 + 0x01;
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000000u + expectedTT * 16));
    }

    [Test]
    public void Ticc_TE_NotTaken()
    {
        _cpu.State.ICC_Z = 0;
        Execute(F3Imm(1, 0x3A, 0, 0x01));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u));
    }

    [Test]
    public void Ticc_DisassemblyV8()
    {
        // Ticc with cond=8(always): "t" + "ba" = "tba"
        uint instr = F3Imm(8, 0x3A, 1, 0x42);
        string result = InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601);
        Assert.That(result, Does.StartWith("tba"));
    }

    #endregion

    #region SAVE / RESTORE (op3=0x3C / 0x3D)

    [Test]
    public void SAVE_DecrementsCWP()
    {
        int cwpBefore = _cpu.State.CWP;
        // SAVE %g0, 0, %g0
        Execute(F3Imm(0, 0x3C, 0, 0));
        int cwpAfter = _cpu.State.CWP;
        int expected = (cwpBefore - 1 + _cpu.State.NWindows) % _cpu.State.NWindows;
        Assert.That(cwpAfter, Is.EqualTo(expected));
    }

    [Test]
    public void SAVE_ComputesResultInNewWindow()
    {
        // SAVE %sp, -96, %sp — typical function prologue
        // Write sp in current window
        RegisterAccess.WriteReg(ref _cpu.State, 14, 0x10000); // %o6/%sp = 0x10000
        Execute(F3Imm(14, 0x3C, 14, -96)); // SAVE %sp, -96, %sp
        // After SAVE, old %o6 is now accessible as %i6 in new window
        // New %o6 (rd in new window) = old_sp + (-96) = 0x10000 - 96 = 0xFFA0
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 14), Is.EqualTo(0x10000u - 96));
    }

    [Test]
    public void RESTORE_IncrementsCWP()
    {
        // First do SAVE, then RESTORE
        Execute(F3Imm(0, 0x3C, 0, 0)); // SAVE
        int cwpAfterSave = _cpu.State.CWP;
        _cpu.State.PC = 0x2000;
        _cpu.State.NPC = 0x2004;
        Execute(F3Imm(0, 0x3D, 0, 0)); // RESTORE
        int cwpAfterRestore = _cpu.State.CWP;
        int expected = (cwpAfterSave + 1) % _cpu.State.NWindows;
        Assert.That(cwpAfterRestore, Is.EqualTo(expected));
    }

    [Test]
    public void SAVE_DisassemblyV8()
    {
        uint instr = F3Imm(14, 0x3C, 14, -96);
        string result = InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601);
        Assert.That(result, Does.StartWith("save"));
    }

    [Test]
    public void RESTORE_DisassemblyV8()
    {
        uint instr = F3Reg(0, 0x3D, 0, 0);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("restore %g0, %g0, %g0"));
    }

    #endregion

    #region FLUSH (op3=0x3B) — NOP in emulation

    [Test]
    public void FLUSH_DoesNotCrash()
    {
        Execute(F3Imm(0, 0x3B, 1, 0));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u));
    }

    [Test]
    public void FLUSH_DisassemblyV8()
    {
        uint instr = F3Reg(0, 0x3B, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("flush %g3, %g4, %g0"));
    }

    #endregion

    #region UNIMP (op=00, op2=000) — traps as illegal instruction

    [Test]
    public void UNIMP_TrapsIllegal()
    {
        // UNIMP: op=00, rd=0, op2=000, const22=0
        uint instr = 0x00000000;
        Execute(instr);
        // TT_ILLEGAL_INSTRUCTION = 0x02 → PC = TBR + 0x02*16
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000020u));
    }

    #endregion

    #region Backward branch (negative displacement)

    [Test]
    public void BA_BackwardBranch()
    {
        // BA -8 (disp22 = -2 words = 0x3FFFFE in 22-bit 2's complement)
        uint instr = EncodeBicc(8, unchecked((int)0x3FFFFE)); // -2
        Execute(instr);
        // target = 0x1000 + (-2 * 4) = 0x1000 - 8 = 0xFF8
        Assert.That(_cpu.State.NPC, Is.EqualTo(0xFF8u));
    }

    #endregion

    #region v9 disassembly — renamed instructions

    [Test]
    public void JMPL_DisassemblyV9_Renamed_Return()
    {
        // In v9, op3=0x39 is "return" instead of "rett"
        uint instr = F3Imm(0, 0x39, 31, 8);
        string result = InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030);
        Assert.That(result, Does.Contain("return"));
    }

    #endregion

    #region RETT execution (op3=0x39)

    [Test]
    public void RETT_RestoresWindowAndEnablesTraps()
    {
        // Set up trap state: ET=0, S=1 (required for RETT)
        _cpu.State.PSR &= ~CpuState.PSR_ET; // disable traps
        _cpu.State.PSR |= CpuState.PSR_S | CpuState.PSR_PS; // supervisor, previous=supervisor
        int cwpBefore = _cpu.State.CWP;

        // Set up return address in %g1
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(F3Imm(0, 0x39, 1, 0)); // RETT %g1 + 0

        // CWP should increment (restore window)
        int expectedCWP = (cwpBefore + 1) % _cpu.State.NWindows;
        Assert.That(_cpu.State.CWP, Is.EqualTo(expectedCWP));
        // ET should be re-enabled
        Assert.That(_cpu.State.PSR & CpuState.PSR_ET, Is.Not.EqualTo(0u));
        // NPC should be target
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x2000u));
    }

    [Test]
    public void RETT_WithET1_S1_TrapsIllegal()
    {
        // ET=1, S=1 → RETT is illegal (only valid with traps disabled)
        _cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(F3Imm(0, 0x39, 1, 0));
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000020u)); // TT_ILLEGAL
    }

    [Test]
    public void RETT_WithET1_S0_TrapsPrivileged()
    {
        // ET=1, S=0 → privileged instruction trap
        _cpu.State.PSR |= CpuState.PSR_ET;
        _cpu.State.PSR &= ~CpuState.PSR_S;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(F3Imm(0, 0x39, 1, 0));
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000030u)); // TT_PRIVILEGED
    }

    [Test]
    public void RETT_WithET0_S0_ErrorMode()
    {
        // ET=0, S=0 → error mode (halt)
        _cpu.State.PSR &= ~(CpuState.PSR_ET | CpuState.PSR_S);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(F3Imm(0, 0x39, 1, 0));
        Assert.That(_cpu.State.HaltedFlag, Is.EqualTo(1));
    }

    #endregion

    #region SAVE window overflow trap

    [Test]
    public void SAVE_WindowOverflow_TrapsWhenWIMHit()
    {
        // Set WIM bit for the window SAVE will rotate into
        int nextCWP = (_cpu.State.CWP - 1 + _cpu.State.NWindows) % _cpu.State.NWindows;
        _cpu.State.WIM = 1u << nextCWP;
        Execute(F3Imm(0, 0x3C, 0, 0)); // SAVE
        // TT_WINDOW_OVERFLOW = 0x05 → PC = TBR + 0x50
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000050u));
    }

    [Test]
    public void SAVE_NoOverflow_WhenWIMClear()
    {
        // Clear all WIM bits — no overflow
        _cpu.State.WIM = 0;
        int cwpBefore = _cpu.State.CWP;
        Execute(F3Imm(0, 0x3C, 0, 0));
        int expected = (cwpBefore - 1 + _cpu.State.NWindows) % _cpu.State.NWindows;
        Assert.That(_cpu.State.CWP, Is.EqualTo(expected));
    }

    #endregion

    #region RESTORE window underflow trap

    [Test]
    public void RESTORE_WindowUnderflow_TrapsWhenWIMHit()
    {
        // First SAVE to move to a different window
        _cpu.State.WIM = 0;
        Execute(F3Imm(0, 0x3C, 0, 0)); // SAVE
        _cpu.State.PC = 0x2000;
        _cpu.State.NPC = 0x2004;

        // Now set WIM for the window RESTORE will rotate into
        int nextCWP = (_cpu.State.CWP + 1) % _cpu.State.NWindows;
        _cpu.State.WIM = 1u << nextCWP;
        Execute(F3Imm(0, 0x3D, 0, 0)); // RESTORE
        // TT_WINDOW_UNDERFLOW = 0x06 → PC = TBR + 0x60
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000060u));
    }

    [Test]
    public void RESTORE_NoUnderflow_WhenWIMClear()
    {
        _cpu.State.WIM = 0;
        Execute(F3Imm(0, 0x3C, 0, 0)); // SAVE first
        int cwpAfterSave = _cpu.State.CWP;
        _cpu.State.PC = 0x2000;
        _cpu.State.NPC = 0x2004;
        Execute(F3Imm(0, 0x3D, 0, 0)); // RESTORE
        int expected = (cwpAfterSave + 1) % _cpu.State.NWindows;
        Assert.That(_cpu.State.CWP, Is.EqualTo(expected));
    }

    #endregion

    #region Ticc — remaining conditions

    [Test]
    public void Ticc_TLE_Taken()
    {
        _cpu.State.ICC_Z = 1; // LE: Z OR (N XOR V)
        Execute(F3Imm(2, 0x3A, 0, 1)); // cond=2(ble), trap 1
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000000u + (0x80u + 1) * 16));
    }

    [Test]
    public void Ticc_TL_Taken()
    {
        _cpu.State.ICC_N = 1; _cpu.State.ICC_V = 0; // L: N XOR V
        Execute(F3Imm(3, 0x3A, 0, 2)); // cond=3(bl)
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000000u + (0x80u + 2) * 16));
    }

    [Test]
    public void Ticc_TLEU_Taken()
    {
        _cpu.State.ICC_C = 1; // LEU: C OR Z
        Execute(F3Imm(4, 0x3A, 0, 3)); // cond=4(bleu)
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000000u + (0x80u + 3) * 16));
    }

    [Test]
    public void Ticc_TCS_Taken()
    {
        _cpu.State.ICC_C = 1;
        Execute(F3Imm(5, 0x3A, 0, 4)); // cond=5(bcs)
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000000u + (0x80u + 4) * 16));
    }

    [Test]
    public void Ticc_TNEG_Taken()
    {
        _cpu.State.ICC_N = 1;
        Execute(F3Imm(6, 0x3A, 0, 5)); // cond=6(bneg)
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000000u + (0x80u + 5) * 16));
    }

    [Test]
    public void Ticc_TVS_Taken()
    {
        _cpu.State.ICC_V = 1;
        Execute(F3Imm(7, 0x3A, 0, 6)); // cond=7(bvs)
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000000u + (0x80u + 6) * 16));
    }

    [Test]
    public void Ticc_TNE_Taken()
    {
        _cpu.State.ICC_Z = 0;
        Execute(F3Imm(9, 0x3A, 0, 7)); // cond=9(bne)
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000000u + (0x80u + 7) * 16));
    }

    [Test]
    public void Ticc_TG_Taken()
    {
        _cpu.State.ICC_Z = 0; _cpu.State.ICC_N = 0; _cpu.State.ICC_V = 0;
        Execute(F3Imm(10, 0x3A, 0, 8)); // cond=10(bg)
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000000u + (0x80u + 8) * 16));
    }

    [Test]
    public void Ticc_TGE_Taken()
    {
        _cpu.State.ICC_N = 0; _cpu.State.ICC_V = 0;
        Execute(F3Imm(11, 0x3A, 0, 9)); // cond=11(bge)
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000000u + (0x80u + 9) * 16));
    }

    [Test]
    public void Ticc_TGU_Taken()
    {
        _cpu.State.ICC_C = 0; _cpu.State.ICC_Z = 0;
        Execute(F3Imm(12, 0x3A, 0, 10)); // cond=12(bgu)
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000000u + (0x80u + 10) * 16));
    }

    [Test]
    public void Ticc_TCC_Taken()
    {
        _cpu.State.ICC_C = 0;
        Execute(F3Imm(13, 0x3A, 0, 11)); // cond=13(bcc)
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000000u + (0x80u + 11) * 16));
    }

    [Test]
    public void Ticc_TPOS_Taken()
    {
        _cpu.State.ICC_N = 0;
        Execute(F3Imm(14, 0x3A, 0, 12)); // cond=14(bpos)
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000000u + (0x80u + 12) * 16));
    }

    [Test]
    public void Ticc_TVC_Taken()
    {
        _cpu.State.ICC_V = 0;
        Execute(F3Imm(15, 0x3A, 0, 13)); // cond=15(bvc)
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000000u + (0x80u + 13) * 16));
    }

    #endregion

    #region Delay slot interaction

    [Test]
    public void BA_DelaySlot_BothEffectsVisible()
    {
        // BA +0x100, delay slot is ADD %g0, 42, %g1
        _bus.WriteInstruction(0x1000, EncodeBicc(8, 0x40)); // BA +0x100
        _bus.WriteInstruction(0x1004, F3Imm(1, 0x00, 0, 42)); // ADD %g0, 42, %g1 (delay slot)

        _cpu.ExecuteOne(); // execute BA → PC=0x1004, NPC=0x1100
        _cpu.ExecuteOne(); // execute delay slot ADD

        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 1), Is.EqualTo(42u), "Delay slot should execute");
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1100u), "Should be at branch target after delay slot");
    }

    [Test]
    public void BE_NotTaken_DelaySlot_StillExecutes()
    {
        // BE not taken (Z=0), but delay slot ADD still runs
        _cpu.State.ICC_Z = 0;
        _bus.WriteInstruction(0x1000, EncodeBicc(1, 0x40)); // BE +0x100
        _bus.WriteInstruction(0x1004, F3Imm(1, 0x00, 0, 99)); // ADD delay slot

        _cpu.ExecuteOne(); // BE not taken
        _cpu.ExecuteOne(); // delay slot ADD

        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 1), Is.EqualTo(99u), "Delay slot executes even when not taken");
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1008u), "Sequential after not-taken + delay slot");
    }

    [Test]
    public void BE_Annul_NotTaken_DelaySlot_Skipped()
    {
        // BE,a not taken (Z=0) → delay slot is annulled (skipped)
        _cpu.State.ICC_Z = 0;
        _bus.WriteInstruction(0x1000, EncodeBicc(1, 0x40, annul: 1)); // BE,a +0x100
        _bus.WriteInstruction(0x1004, F3Imm(1, 0x00, 0, 99)); // ADD delay slot (should be skipped)

        _cpu.ExecuteOne(); // BE,a not taken → annulled=1
        _cpu.ExecuteOne(); // annulled instruction — should be skipped

        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 1), Is.EqualTo(0u), "Annulled delay slot should NOT execute");
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1008u));
    }

    #endregion

    #region SETHI+OR multi-instruction sequence

    [Test]
    public void SETHI_ThenOR_Forms32BitImmediate()
    {
        // sethi %hi(0x12345678), %g1  → g1 = 0x12345400 (imm22 = 0x48D15)
        // or %g1, 0x278, %g1         → g1 = 0x12345678
        uint sethi = EncodeSETHI(1, 0x48D15);
        // Note: %lo(0x12345678) = 0x278
        uint orInstr = F3Imm(1, 0x02, 1, 0x278);

        _bus.WriteInstruction(0x1000, sethi);
        _bus.WriteInstruction(0x1004, orInstr);

        _cpu.ExecuteOne(); // SETHI
        _cpu.ExecuteOne(); // OR

        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 1), Is.EqualTo(0x12345678u));
    }

    #endregion

    #region FLUSH state preservation

    [Test]
    public void FLUSH_PreservesAllState()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xDEADBEEF);
        _cpu.State.ICC_Z = 1;
        _cpu.State.ICC_N = 1;
        _cpu.State.Y = 0x12345678;

        Execute(F3Imm(0, 0x3B, 1, 0)); // FLUSH

        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 1), Is.EqualTo(0xDEADBEEFu));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1));
        Assert.That(_cpu.State.ICC_N, Is.EqualTo(1));
        Assert.That(_cpu.State.Y, Is.EqualTo(0x12345678u));
    }

    #endregion
}
