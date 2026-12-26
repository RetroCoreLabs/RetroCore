// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// System instruction edge case tests.
/// Tests WRPSR, WRTBR, WRWIM, RETT, RDY/WRY with boundary conditions.
/// </summary>
[TestFixture]
public class SystemInstructionTests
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
        _cpu.State.WIM = 0;
    }

    private void Execute(uint instruction)
    {
        _bus.WriteInstruction(_cpu.State.PC, instruction);
        _cpu.ExecuteOne();
    }

    // ── WRPSR ───────────────────────────────────────────────────────

    [Test]
    public void WRPSR_PreservesIMPL_VER()
    {
        uint oldImplVer = _cpu.State.PSR & (CpuState.PSR_IMPL | CpuState.PSR_VER);

        // Try to overwrite IMPL/VER with WRPSR
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF);
        Execute((2u << 30) | (0u << 25) | (0x31u << 19) | (1u << 14) | (1u << 13));

        // If it trapped (CWP=31 is invalid), check that IMPL/VER are still preserved
        // Either way, IMPL/VER should not change
        uint newImplVer = _cpu.State.PSR & (CpuState.PSR_IMPL | CpuState.PSR_VER);
        Assert.That(newImplVer, Is.EqualTo(oldImplVer), "IMPL/VER must be preserved by WRPSR");
    }

    [Test]
    public void WRPSR_XOR_Operation()
    {
        // WRPSR uses XOR: result = rs1 ^ rs2
        // PSR_S=0x80, PSR_ET=0x20, CWP=5 => 0xA5
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x000000A5); // S=1(bit7), ET=1(bit5), CWP=5
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0x00000000);

        // WRPSR %g1, %g2: op=10, rd=0, op3=110001, rs1=1, i=0, rs2=2
        Execute((2u << 30) | (0u << 25) | (0x31u << 19) | (1u << 14) | 2u);

        // XOR with 0 should give the value directly
        Assert.That(_cpu.State.CWP, Is.EqualTo(5));
        Assert.That(_cpu.State.PSR & CpuState.PSR_S, Is.Not.EqualTo(0u), "S should be set (bit 7)");
        Assert.That(_cpu.State.PSR & CpuState.PSR_ET, Is.Not.EqualTo(0u), "ET should be set (bit 5)");
    }

    [Test]
    [TestCase(0)]
    [TestCase(3)]
    [TestCase(7)] // Max valid for CY7C601 (8 windows)
    public void WRPSR_ValidCWP_UpdatesWindowBase(int cwp)
    {
        uint newPSR = CpuState.PSR_S | CpuState.PSR_ET | (uint)cwp;
        RegisterAccess.WriteReg(ref _cpu.State, 1, newPSR);
        Execute((2u << 30) | (0u << 25) | (0x31u << 19) | (1u << 14) | (1u << 13));

        Assert.That(_cpu.State.CWP, Is.EqualTo(cwp));
        Assert.That(_cpu.State.WindowBase, Is.EqualTo(cwp * 16 + 8));
    }

    [Test]
    public void WRPSR_SyncsICCFlags()
    {
        // Set ICC: N=1, Z=0, V=1, C=0 = bits 23,21 set = 0x00A00000
        uint newPSR = CpuState.PSR_S | CpuState.PSR_ET | CpuState.PSR_ICC_N | CpuState.PSR_ICC_V;
        RegisterAccess.WriteReg(ref _cpu.State, 1, newPSR);
        Execute((2u << 30) | (0u << 25) | (0x31u << 19) | (1u << 14) | (1u << 13));

        Assert.That(_cpu.State.ICC_N, Is.EqualTo(1));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(0));
        Assert.That(_cpu.State.ICC_V, Is.EqualTo(1));
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(0));
    }

    [Test]
    public void WRPSR_InUserMode_TrapsPrivileged()
    {
        _cpu.State.PSR &= ~CpuState.PSR_S; // User mode

        RegisterAccess.WriteReg(ref _cpu.State, 1, CpuState.PSR_S);
        Execute((2u << 30) | (0u << 25) | (0x31u << 19) | (1u << 14) | (1u << 13));

        Assert.That((_cpu.State.TBR >> 4) & 0xFF, Is.EqualTo(0x03));
    }

    // ── WRTBR ───────────────────────────────────────────────────────

    [Test]
    public void WRTBR_OnlyWritesTBA()
    {
        // Set initial TBR with known TT
        _cpu.State.TBR = 0x00040000 | (0x42u << 4);

        // WRTBR to change TBA
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x00080000);
        Execute((2u << 30) | (0u << 25) | (0x33u << 19) | (1u << 14) | (1u << 13));

        // TBA should change, TT should be preserved, low 4 bits should be 0
        Assert.That(_cpu.State.TBR & 0xFFFFF000, Is.EqualTo(0x00080000u));
        Assert.That((_cpu.State.TBR >> 4) & 0xFF, Is.EqualTo(0x42u), "TT must be preserved");
        Assert.That(_cpu.State.TBR & 0xF, Is.EqualTo(0u), "Low 4 bits must be 0");
    }

    // ── WRWIM ───────────────────────────────────────────────────────

    [Test]
    public void WRWIM_MasksToNWindows()
    {
        // CY7C601 has 8 windows, so only bits 0-7 should be kept
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF);
        // WRWIM %g1, 0
        Execute((2u << 30) | (0u << 25) | (0x32u << 19) | (1u << 14) | (1u << 13));

        Assert.That(_cpu.State.WIM, Is.EqualTo(0xFFu), "WIM should be masked to NWindows bits");
    }

    // ── RDY / WRY ───────────────────────────────────────────────────

    [Test]
    public void WRY_ThenRDY_RoundTrip()
    {
        // WRY %g1, 0: write 0xDEADBEEF to Y
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xDEADBEEF);
        Execute((2u << 30) | (0u << 25) | (0x30u << 19) | (1u << 14) | (1u << 13));

        Assert.That(_cpu.State.Y, Is.EqualTo(0xDEADBEEFu));

        // RDY %g2: read Y into g2
        Execute((2u << 30) | (2u << 25) | (0x28u << 19));

        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xDEADBEEFu));
    }

    [Test]
    public void WRY_UsesXOR()
    {
        // WRY %g1, %g2: Y = g1 ^ g2
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFF00FF00);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0x00FF00FF);
        Execute((2u << 30) | (0u << 25) | (0x30u << 19) | (1u << 14) | 2u);

        Assert.That(_cpu.State.Y, Is.EqualTo(0xFFFFFFFFu), "WRY should XOR rs1 and rs2");
    }

    // ── RETT edge cases ─────────────────────────────────────────────

    [Test]
    public void RETT_WithET0_S1_Succeeds()
    {
        // This is the normal case: trap handler (ET=0, S=1) calling RETT
        _cpu.State.PSR = (_cpu.State.PSR & ~CpuState.PSR_ET) | CpuState.PSR_S | CpuState.PSR_PS;
        _cpu.State.CWP = 2;
        _cpu.State.PSR = (_cpu.State.PSR & ~CpuState.PSR_CWP) | 2u;
        RegisterAccess.UpdateWindowBase(ref _cpu.State);

        // Set l1/l2 to return addresses
        RegisterAccess.WriteReg(ref _cpu.State, 17, 0x2000); // return PC
        RegisterAccess.WriteReg(ref _cpu.State, 18, 0x2004); // return nPC

        // RETT %l2, 0
        Execute((2u << 30) | (0u << 25) | (0x39u << 19) | (18u << 14) | (1u << 13));

        // Should have succeeded: CWP incremented, ET re-enabled
        Assert.That(_cpu.State.CWP, Is.EqualTo(3));
        Assert.That(_cpu.State.PSR & CpuState.PSR_ET, Is.Not.EqualTo(0u));
    }

    [Test]
    public void RETT_WithET0_S0_ErrorMode()
    {
        // ET=0, S=0: error mode -> halt
        _cpu.State.PSR &= ~(CpuState.PSR_ET | CpuState.PSR_S);

        Execute((2u << 30) | (0u << 25) | (0x39u << 19) | (17u << 14) | (1u << 13));

        Assert.That(_cpu.State.HaltedFlag, Is.EqualTo(1), "RETT with ET=0, S=0 should halt (error mode)");
    }

    // ── RDPSR / RDWIM / RDTBR ───────────────────────────────────────

    [Test]
    public void RDPSR_IncludesICCFlags()
    {
        _cpu.State.ICC_N = 1;
        _cpu.State.ICC_Z = 0;
        _cpu.State.ICC_V = 1;
        _cpu.State.ICC_C = 1;
        RegisterAccess.SyncPSRFromICC(ref _cpu.State);

        // RDPSR %g1
        Execute((2u << 30) | (1u << 25) | (0x29u << 19));

        uint psr = RegisterAccess.ReadReg(ref _cpu.State, 1);
        Assert.That(psr & CpuState.PSR_ICC_N, Is.Not.EqualTo(0u), "N flag should be in PSR");
        Assert.That(psr & CpuState.PSR_ICC_Z, Is.EqualTo(0u), "Z flag should be clear in PSR");
        Assert.That(psr & CpuState.PSR_ICC_V, Is.Not.EqualTo(0u), "V flag should be in PSR");
        Assert.That(psr & CpuState.PSR_ICC_C, Is.Not.EqualTo(0u), "C flag should be in PSR");
    }
}
