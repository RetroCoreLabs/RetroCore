// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Regression tests for all bugs discovered during code audit.
/// Each test is named after the bug number and would have caught the bug before the fix.
/// </summary>
[TestFixture]
public class BugRegressionTests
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

    private static uint EncodeF3Reg(int op, int rd, int op3, int rs1, int rs2)
    {
        return (uint)(((uint)op << 30) | ((uint)rd << 25) | ((uint)op3 << 19)
            | ((uint)rs1 << 14) | (uint)rs2);
    }

    private static uint EncodeF3Imm(int op, int rd, int op3, int rs1, int simm13)
    {
        return (uint)(((uint)op << 30) | ((uint)rd << 25) | ((uint)op3 << 19)
            | ((uint)rs1 << 14) | (1u << 13) | ((uint)simm13 & 0x1FFF));
    }

    // ── Bug #1: SUBXcc carry overflow ───────────────────────────────

    [Test]
    public void Bug1_SUBXcc_Src2PlusCarryOverflows32Bits()
    {
        // src1=0, src2=0xFFFFFFFF, carry=1 => effective subtrahend is 0x100000000
        // 0 - 0x100000000 = 0 (wraps), but borrow MUST be set
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0xFFFFFFFF);
        _cpu.State.ICC_C = 1;
        RegisterAccess.SyncPSRFromICC(ref _cpu.State);

        Execute(EncodeF3Reg(2, 2, 0x1C, 1, 3)); // SUBXcc %g1, %g3, %g2

        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0u));
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(1), "Bug #1: Borrow must be detected via 64-bit");
    }

    // ── Bug #5: FBfcc missing FBA,a annul ───────────────────────────

    [Test]
    public void Bug5_FBfcc_FBA_Annul_WhenTaken()
    {
        _cpu.State.PSR |= CpuState.PSR_EF; // Enable FPU

        // FBA,a: op=00, a=1, cond=1000(always), op2=110, disp22=4
        uint fbaa = (0u << 30) | (1u << 29) | (8u << 25) | (6u << 22) | 4u;
        Execute(fbaa);

        Assert.That(_cpu.State.Annulled, Is.EqualTo(1), "Bug #5: FBA,a must annul delay slot when taken");
    }

    // ── Bug #6: POPC missing rs1==0 check ───────────────────────────

    [Test]
    public void Bug6_POPC_NonZeroRs1_TrapsIllegal()
    {
        var cpu9 = new SPARCCpu(_bus, CpuLevel.STP1030);
        cpu9.State.PC = 0x1000;
        cpu9.State.NPC = 0x1004;
        cpu9.State.TBA64 = 0x00040000;

        // POPC with rs1=1 (should be 0): op=10, rd=2, op3=101110, rs1=1, i=0, rs2=3
        uint popc = (2u << 30) | (2u << 25) | (0x2Eu << 19) | (1u << 14) | 3u;
        _bus.WriteInstruction(0x1000, popc);
        cpu9.ExecuteOne();

        // Should have trapped (TL incremented for v9)
        Assert.That(cpu9.State.TL, Is.GreaterThan(0), "Bug #6: POPC with rs1!=0 must trap");
    }

    // ── Bug #8: Missing UNIMP handler ───────────────────────────────

    [Test]
    public void Bug8_UNIMP_TrapsIllegalInstruction()
    {
        // op=00, op2=000: UNIMP
        Execute(0x00000000);
        Assert.That((_cpu.State.TBR >> 4) & 0xFF, Is.EqualTo(0x02), "Bug #8: UNIMP must trap illegal_instruction");
    }

    [Test]
    public void Bug8_CBccc_TrapsCpDisabled()
    {
        // op=00, cond=8(always), op2=111, disp22=4
        uint cbccc = (0u << 30) | (8u << 25) | (7u << 22) | 4u;
        Execute(cbccc);
        Assert.That((_cpu.State.TBR >> 4) & 0xFF, Is.EqualTo(0x24), "Bug #8: CBccc with no coprocessor must trap cp_disabled (SPARC V8 B.23, Appendix C)");
    }

    // ── Bug #9: RETT with ET=1 should trap ──────────────────────────

    [Test]
    public void Bug9_RETT_WithET1_AndSupervisor_TrapsIllegal()
    {
        // ET=1 and S=1: RETT is illegal (must be in trap handler with ET=0)
        _cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;

        // RETT %l1, 0: op=10, rd=0, op3=111001, rs1=17(%l1), i=1, simm13=0
        Execute((2u << 30) | (0u << 25) | (0x39u << 19) | (17u << 14) | (1u << 13));

        Assert.That((_cpu.State.TBR >> 4) & 0xFF, Is.EqualTo(0x02),
            "Bug #9: RETT with ET=1 and S=1 must trap as illegal_instruction");
    }

    [Test]
    public void Bug9_RETT_WithET1_UserMode_TrapsPrivileged()
    {
        _cpu.State.PSR = (_cpu.State.PSR | CpuState.PSR_ET) & ~CpuState.PSR_S; // ET=1, S=0

        Execute((2u << 30) | (0u << 25) | (0x39u << 19) | (17u << 14) | (1u << 13));

        Assert.That((_cpu.State.TBR >> 4) & 0xFF, Is.EqualTo(0x03),
            "Bug #9: RETT with ET=1 and S=0 must trap as privileged_instruction");
    }

    // ── Bug #10: WRPSR invalid CWP must trap ────────────────────────

    [Test]
    public void Bug10_WRPSR_InvalidCWP_TrapsIllegal()
    {
        // CY7C601 has 8 windows (CWP 0-7). CWP=8 is invalid.
        // Write PSR with CWP=8: S=1, ET=1, CWP=8
        uint newPSR = CpuState.PSR_S | CpuState.PSR_ET | 8;
        RegisterAccess.WriteReg(ref _cpu.State, 1, newPSR);

        // WRPSR %g1, 0, %psr
        Execute((2u << 30) | (0u << 25) | (0x31u << 19) | (1u << 14) | (1u << 13));

        Assert.That((_cpu.State.TBR >> 4) & 0xFF, Is.EqualTo(0x02),
            "Bug #10: WRPSR with CWP >= NWindows must trap as illegal_instruction");
    }

    [Test]
    public void Bug10_WRPSR_ValidCWP_Succeeds()
    {
        uint newPSR = CpuState.PSR_S | CpuState.PSR_ET | 5; // CWP=5, valid for 8 windows
        RegisterAccess.WriteReg(ref _cpu.State, 1, newPSR);

        Execute((2u << 30) | (0u << 25) | (0x31u << 19) | (1u << 14) | (1u << 13));

        Assert.That(_cpu.State.CWP, Is.EqualTo(5), "Bug #10: Valid CWP should be accepted");
    }

    // ── Bug #11: WRTBR must preserve TT field ───────────────────────

    [Test]
    public void Bug11_WRTBR_PreservesTTField()
    {
        // Set TBR with a known TT value via a trap
        _cpu.State.TBR = 0xFF000000 | (0x42u << 4); // TBA=0xFF000000, TT=0x42

        // WRTBR to set new TBA, should preserve TT
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x00040000);

        // WRTBR %g1, 0, %tbr
        Execute((2u << 30) | (0u << 25) | (0x33u << 19) | (1u << 14) | (1u << 13));

        uint newTBR = _cpu.State.TBR;
        uint newTBA = newTBR & 0xFFFFF000;
        uint preservedTT = (newTBR >> 4) & 0xFF;

        Assert.That(newTBA, Is.EqualTo(0x00040000u), "TBA should be updated");
        Assert.That(preservedTT, Is.EqualTo(0x42u), "Bug #11: TT field must be preserved");
    }

    // ── Bug #4: v9 TT truncation ────────────────────────────────────

    [Test]
    public unsafe void Bug4_Trap64_TT_Full9Bits()
    {
        var cpu9 = new SPARCCpu(_bus, CpuLevel.STP1030);
        cpu9.State.PC = 0x1000;
        cpu9.State.NPC = 0x1004;
        cpu9.State.TBA64 = 0x00040000;

        // Trigger software trap with number 127 -> TT = 0x100 + 127 = 0x17F (9 bits needed)
        ExceptionHandling.SoftwareTrap64(ref cpu9.State, 127);

        Assert.That(cpu9.State.TL, Is.EqualTo(1));
        Assert.That(cpu9.State.TT[0], Is.EqualTo(0x17Fu),
            "Bug #4: TT must store full 9-bit trap type (0x17F), not truncated byte (0x7F)");
    }

    // ── Bug #3: RDPR/WRPR register numbering ────────────────────────

    [Test]
    public void Bug3_RDPR_TPC_IsRegister0()
    {
        var cpu9 = new SPARCCpu(_bus, CpuLevel.STP1030);
        cpu9.State.PC = 0x1000;
        cpu9.State.NPC = 0x1004;

        // Take a trap to set TPC
        cpu9.State.PC64 = 0xDEAD0000;
        cpu9.State.NPC64 = 0xDEAD0004;
        ExceptionHandling.Trap64(ref cpu9.State, 0x010);

        // RDPR %tpc, %g1: op=10, rd=1, op3=101001, rs1=0(pr#0=TPC)
        uint rdpr = (2u << 30) | (1u << 25) | (0x29u << 19) | (0u << 14);
        _bus.WriteInstruction(cpu9.State.PC, rdpr);
        cpu9.ExecuteOne();

        Assert.That(RegisterAccess.ReadReg64(ref cpu9.State, 1), Is.EqualTo(0xDEAD0000UL),
            "Bug #3: RDPR pr#0 must read TPC (not PSTATE)");
    }

    // ── Bug #2: v9 ins register mapping ─────────────────────────────

    [Test]
    public void Bug2_V9_InsRegisters_OverlapWithPreviousWindowOuts()
    {
        var cpu9 = new SPARCCpu(_bus, CpuLevel.STP1030);
        cpu9.State.PC = 0x1000;
        cpu9.State.NPC = 0x1004;
        cpu9.State.CWP = 3;
        RegisterAccess.UpdateWindowBase64(ref cpu9.State);

        // Write o0 (r8) in current window (CWP=3)
        RegisterAccess.WriteReg64(ref cpu9.State, 8, 0xBEEF_CAFE_1234_5678UL);

        // SAVE to CWP=2
        cpu9.State.CWP = 2;
        RegisterAccess.UpdateWindowBase64(ref cpu9.State);

        // Read i0 (r24) in new window (CWP=2) — should be same as old o0
        ulong i0 = RegisterAccess.ReadReg64(ref cpu9.State, 24);

        Assert.That(i0, Is.EqualTo(0xBEEF_CAFE_1234_5678UL),
            "Bug #2: v9 ins registers must overlap with previous window's outs (reversed CWP mapping)");
    }
}
