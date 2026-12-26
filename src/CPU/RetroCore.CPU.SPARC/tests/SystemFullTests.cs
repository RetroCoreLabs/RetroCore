// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Comprehensive tests for SPARC system/privileged instructions.
/// v8: RDASR/RDY(0x28), WRASR/WRY(0x30), RDPSR(0x29), WRPSR(0x31),
///     RDWIM(0x2A), WRWIM(0x32), RDTBR(0x2B), WRTBR(0x33).
///
/// All PSR/WIM/TBR instructions are privileged (supervisor only).
/// WRY/WRASR use XOR semantics: result = rs1 XOR operand2.
/// WRPSR uses XOR semantics and preserves impl/ver.
///
/// v9: PSR/WIM/TBR replaced by RDPR/WRPR with privileged register names.
/// Reference: SPARC v8 manual Appendix B, v9 manual A.42/A.62/A.63.
/// </summary>
[TestFixture]
public class SystemFullTests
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

    private static uint F3Reg(int rd, int op3, int rs1, int rs2)
    {
        return (uint)((2 << 30) | (rd << 25) | (op3 << 19) | (rs1 << 14) | rs2);
    }

    private static uint F3Imm(int rd, int op3, int rs1, int simm13)
    {
        return (uint)((2 << 30) | (rd << 25) | (op3 << 19) | (rs1 << 14) | (1 << 13) | (simm13 & 0x1FFF));
    }

    #region RDY / RDASR (op3=0x28)

    [Test]
    public void RDY_ReadsYRegister()
    {
        _cpu.State.Y = 0xDEADBEEF;
        // RDY %g2: op=10, rd=2, op3=101000, rs1=0 (Y)
        Execute(F3Reg(2, 0x28, 0, 0));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xDEADBEEFu));
    }

    [Test]
    public void RDY_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x28, 0, 0);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("rd %y, %g5"));
    }

    [Test]
    public void RDY_DisassemblyV9()
    {
        uint instr = F3Reg(5, 0x28, 0, 0);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("rd %y, %g5"));
    }

    [Test]
    public void RDASR_DisassemblyV8()
    {
        // RDASR with rs1=5 → "rd %asr5, %g5"
        uint instr = F3Reg(5, 0x28, 5, 0);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("rd %asr5, %g5"));
    }

    [Test]
    public void RDASR_DisassemblyV9_CCR()
    {
        // v9: rs1=2 → "rd %ccr, %g5"
        uint instr = F3Reg(5, 0x28, 2, 0);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("rd %ccr, %g5"));
    }

    [Test]
    public void RDASR_DisassemblyV9_ASI()
    {
        // v9: rs1=3 → "rd %asi, %g5"
        uint instr = F3Reg(5, 0x28, 3, 0);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("rd %asi, %g5"));
    }

    #endregion

    #region WRY / WRASR (op3=0x30) — uses XOR semantics

    [Test]
    public void WRY_BasicWrite()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x12345678);
        // WRY %g1, %g0, %y → Y = g1 XOR g0 = g1
        Execute(F3Reg(0, 0x30, 1, 0));
        Assert.That(_cpu.State.Y, Is.EqualTo(0x12345678u));
    }

    [Test]
    public void WRY_XOR_Semantics()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFF00FF00);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0x0F0F0F0F);
        // WRY %g1, %g2, %y → Y = g1 XOR g2
        Execute(F3Reg(0, 0x30, 1, 2));
        Assert.That(_cpu.State.Y, Is.EqualTo(0xF00FF00Fu));
    }

    [Test]
    public void WRY_ImmediateXOR()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x000000FF);
        Execute(F3Imm(0, 0x30, 1, 0xFF));
        // Y = 0xFF XOR 0xFF = 0
        Assert.That(_cpu.State.Y, Is.EqualTo(0u));
    }

    [Test]
    public void WRY_DisassemblyV8()
    {
        uint instr = F3Reg(0, 0x30, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("wr %g3, %g4, %y"));
    }

    [Test]
    public void WRY_DisassemblyV9()
    {
        uint instr = F3Reg(0, 0x30, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("wr %g3, %g4, %y"));
    }

    [Test]
    public void WRASR_DisassemblyV8()
    {
        // wr %g3, %g4, %asr5
        uint instr = F3Reg(5, 0x30, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("wr %g3, %g4, %asr5"));
    }

    [Test]
    public void WRASR_DisassemblyV9_CCR()
    {
        // v9: rd=2 → "wr %g3, %g4, %ccr"
        uint instr = F3Reg(2, 0x30, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("wr %g3, %g4, %ccr"));
    }

    [Test]
    public void WRASR_DisassemblyV9_FPRS()
    {
        // v9: rd=6 → "wr %g3, %g4, %fprs"
        uint instr = F3Reg(6, 0x30, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("wr %g3, %g4, %fprs"));
    }

    #endregion

    #region RDPSR (op3=0x29) — Privileged, v8 only

    [Test]
    public void RDPSR_ReadsCurrentPSR()
    {
        // RDPSR %g2
        Execute(F3Reg(2, 0x29, 0, 0));
        uint psr = RegisterAccess.ReadReg(ref _cpu.State, 2);
        // Should have S bit and ET bit set (from SetUp)
        Assert.That(psr & CpuState.PSR_S, Is.Not.EqualTo(0u), "S bit should be set");
        Assert.That(psr & CpuState.PSR_ET, Is.Not.EqualTo(0u), "ET bit should be set");
    }

    [Test]
    public void RDPSR_UserMode_Traps()
    {
        _cpu.State.PSR &= ~CpuState.PSR_S;
        Execute(F3Reg(2, 0x29, 0, 0));
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000030u)); // TT_PRIVILEGED = 0x03
    }

    [Test]
    public void RDPSR_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x29, 0, 0);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("rdpsr %g5"));
    }

    [Test]
    public void RDPSR_DisassemblyV9_Becomes_RDPR()
    {
        // v9: op3=0x29 → "rdpr %tpc, %g5" (rs1=0 → %tpc)
        uint instr = F3Reg(5, 0x29, 0, 0);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("rdpr %tpc, %g5"));
    }

    #endregion

    #region WRPSR (op3=0x31) — Privileged, v8 only

    [Test]
    public void WRPSR_XOR_Semantics()
    {
        // WRPSR %g1, 0, %psr → PSR = g1 XOR 0 = g1
        RegisterAccess.WriteReg(ref _cpu.State, 1, CpuState.PSR_S | CpuState.PSR_ET);
        Execute(F3Imm(0, 0x31, 1, 0));
        Assert.That(_cpu.State.PSR & CpuState.PSR_S, Is.Not.EqualTo(0u));
        Assert.That(_cpu.State.PSR & CpuState.PSR_ET, Is.Not.EqualTo(0u));
    }

    [Test]
    public void WRPSR_UserMode_Traps()
    {
        _cpu.State.PSR &= ~CpuState.PSR_S;
        Execute(F3Imm(0, 0x31, 0, 0));
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000030u));
    }

    [Test]
    public void WRPSR_DisassemblyV8()
    {
        uint instr = F3Reg(0, 0x31, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("wrpsr %g3, %g4"));
    }

    [Test]
    public void WRPSR_DisassemblyV9_Becomes_WRPR()
    {
        // v9: op3=0x31, rd=0 → "wrpr %g3, %g4, %tpc"
        uint instr = F3Reg(0, 0x31, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("wrpr %g3, %g4, %tpc"));
    }

    #endregion

    #region RDWIM (op3=0x2A) — Privileged, v8 only

    [Test]
    public void RDWIM_ReadsWIM()
    {
        _cpu.State.WIM = 0x00000003;
        Execute(F3Reg(2, 0x2A, 0, 0));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x00000003u));
    }

    [Test]
    public void RDWIM_UserMode_Traps()
    {
        _cpu.State.PSR &= ~CpuState.PSR_S;
        Execute(F3Reg(2, 0x2A, 0, 0));
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000030u));
    }

    [Test]
    public void RDWIM_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x2A, 0, 0);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("rdwim %g5"));
    }

    #endregion

    #region WRWIM (op3=0x32) — Privileged, v8 only

    [Test]
    public void WRWIM_WritesWIM()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x00000007);
        Execute(F3Imm(0, 0x32, 1, 0));
        // WIM should be masked to NWindows
        Assert.That(_cpu.State.WIM & 0xFF, Is.EqualTo(0x07u));
    }

    [Test]
    public void WRWIM_DisassemblyV8()
    {
        uint instr = F3Reg(0, 0x32, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("wrwim %g3, %g4"));
    }

    #endregion

    #region RDTBR (op3=0x2B) — Privileged, v8 only

    [Test]
    public void RDTBR_ReadsTBR()
    {
        _cpu.State.TBR = 0xFF001230;
        Execute(F3Reg(2, 0x2B, 0, 0));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xFF001230u));
    }

    [Test]
    public void RDTBR_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x2B, 0, 0);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("rdtbr %g5"));
    }

    #endregion

    #region WRTBR (op3=0x33) — Privileged, v8 only

    [Test]
    public void WRTBR_WritesTBA()
    {
        // WRTBR only writes the TBA field (bits 31:12)
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xABCDE000);
        Execute(F3Imm(0, 0x33, 1, 0));
        Assert.That(_cpu.State.TBR & 0xFFFFF000, Is.EqualTo(0xABCDE000u));
    }

    [Test]
    public void WRTBR_DisassemblyV8()
    {
        uint instr = F3Reg(0, 0x33, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("wrtbr %g3, %g4"));
    }

    #endregion

    #region v9 RDPR/WRPR disassembly

    [Test]
    public void RDPR_DisassemblyV9_PSTATE()
    {
        // rdpr %pstate, %g5 → rs1=6
        uint instr = F3Reg(5, 0x29, 6, 0);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("rdpr %pstate, %g5"));
    }

    [Test]
    public void RDPR_DisassemblyV9_TL()
    {
        // rdpr %tl, %g5 → rs1=7
        uint instr = F3Reg(5, 0x29, 7, 0);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("rdpr %tl, %g5"));
    }

    [Test]
    public void RDPR_DisassemblyV9_PIL()
    {
        // rdpr %pil, %g5 → rs1=8
        uint instr = F3Reg(5, 0x29, 8, 0);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("rdpr %pil, %g5"));
    }

    [Test]
    public void WRPR_DisassemblyV9_PSTATE()
    {
        // wrpr %g3, %g4, %pstate → rd=6
        uint instr = F3Reg(6, 0x31, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("wrpr %g3, %g4, %pstate"));
    }

    [Test]
    public void WRPR_DisassemblyV9_CWP()
    {
        // wrpr %g3, %g4, %cwp → rd=9
        uint instr = F3Reg(9, 0x31, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("wrpr %g3, %g4, %cwp"));
    }

    #endregion
}
