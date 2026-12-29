// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

[TestFixture]
public class TrapTests
{
    private TestBus _bus = null!;
    private SPARCCpu _cpu = null!;

    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(0x100000);
        _cpu = new SPARCCpu(_bus, CpuLevel.MB86900);
        _cpu.State.PC = 0x1000;
        _cpu.State.NPC = 0x1004;
        _cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
        _cpu.State.TBR = 0xFF000000; // TBA at high address
    }

    private void Execute(uint instruction)
    {
        _bus.WriteInstruction(_cpu.State.PC, instruction);
        _cpu.ExecuteOne();
    }

    // Ticc: op=10, cond(4) in rd, op3=111010, rs1, i=1, simm13
    private static uint EncodeTicc(int cond, int rs1, int trapNum)
    {
        return (uint)((2 << 30) | (cond << 25) | (0x3A << 19) | (rs1 << 14) | (1 << 13) | (trapNum & 0x7F));
    }

    [Test]
    public void Ticc_TA_AlwaysTraps()
    {
        // TA 0 (trap always, trap number 0)
        Execute(EncodeTicc(ConditionCodes.COND_A, 0, 0));

        // Should have trapped: ET=0, S=1, CWP decremented
        Assert.That((_cpu.State.PSR & CpuState.PSR_ET), Is.EqualTo(0u)); // Traps disabled
        Assert.That((_cpu.State.TBR >> 4) & 0xFF, Is.EqualTo(0x80)); // TT = 0x80 (trap_instruction(0))
    }

    // Two machines in one program: a CPU keeps the instructions of its own level. The table was once
    // shared, so that a v9 CPU made after this one gave it the v9 instructions.
    [Test]
    public void ACpuOfAnotherLevel_DoesNotChangeTheInstructionsOfThisOne()
    {
        _ = new SPARCCpu(new TestBus(0x1000), CpuLevel.STP1030);

        // MOVcc (op=10, op3=0x2C) is a v9 instruction (SPARC V9 manual, appendix A.34): illegal here.
        Execute((2u << 30) | (0x2Cu << 19) | (1u << 13));

        Assert.That((_cpu.State.TBR >> 4) & 0xFF, Is.EqualTo(0x02), "illegal_instruction");
    }

    [Test]
    public void Ticc_TN_NeverTraps()
    {
        uint pcBefore = _cpu.State.PC;
        // TN 0 (trap never) - should not trap
        Execute(EncodeTicc(ConditionCodes.COND_N, 0, 0));

        // ET should still be set
        Assert.That((_cpu.State.PSR & CpuState.PSR_ET), Is.Not.EqualTo(0u));
    }

    [Test]
    public void Ticc_TE_TrapsOnZero()
    {
        _cpu.State.ICC_Z = 1;
        Execute(EncodeTicc(ConditionCodes.COND_E, 0, 5));

        Assert.That((_cpu.State.PSR & CpuState.PSR_ET), Is.EqualTo(0u));
        Assert.That((_cpu.State.TBR >> 4) & 0xFF, Is.EqualTo(0x85)); // 0x80 + 5
    }

    [Test]
    public void Trap_SavesPCToL1L2()
    {
        _cpu.State.CWP = 3;
        RegisterAccess.UpdateWindowBase(ref _cpu.State);

        Execute(EncodeTicc(ConditionCodes.COND_A, 0, 0));

        // CWP should have decremented by 1 (to 2)
        Assert.That(_cpu.State.CWP, Is.EqualTo(2));

        // l1 (r17) and l2 (r18) in the NEW window should have old PC and nPC
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 17), Is.EqualTo(0x1000u)); // PC
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 18), Is.EqualTo(0x1004u)); // nPC
    }

    [Test]
    public void Trap_SetsSupervisorMode()
    {
        // Start in user mode
        _cpu.State.PSR &= ~CpuState.PSR_S;

        Execute(EncodeTicc(ConditionCodes.COND_A, 0, 0));

        // After trap: S=1 (supervisor), PS=0 (was user)
        Assert.That((_cpu.State.PSR & CpuState.PSR_S), Is.Not.EqualTo(0u));
        Assert.That((_cpu.State.PSR & CpuState.PSR_PS), Is.EqualTo(0u));
    }

    [Test]
    public void Trap_PreservesPreviousSupervisor()
    {
        // Already in supervisor mode
        _cpu.State.PSR |= CpuState.PSR_S;

        Execute(EncodeTicc(ConditionCodes.COND_A, 0, 0));

        // PS should be 1 (was supervisor)
        Assert.That((_cpu.State.PSR & CpuState.PSR_PS), Is.Not.EqualTo(0u));
    }

    [Test]
    public void IllegalInstruction_Traps()
    {
        // Format 2 with op2=0 is undefined
        Execute(0x00000000); // op=00, rd=0, op2=000 -> illegal

        Assert.That((_cpu.State.TBR >> 4) & 0xFF, Is.EqualTo(0x02)); // illegal_instruction
    }

    [Test]
    public void PrivilegedInstruction_InUserMode_Traps()
    {
        _cpu.State.PSR &= ~CpuState.PSR_S; // User mode

        // RDPSR: op=10, rd=1, op3=101001, rs1=0, i=0, rs2=0
        Execute((2u << 30) | (1u << 25) | (0x29u << 19));

        Assert.That((_cpu.State.TBR >> 4) & 0xFF, Is.EqualTo(0x03)); // privileged_instruction
    }

    [Test]
    public void WindowOverflow_OnSAVE()
    {
        // Set WIM so the next window is invalid
        int nextCWP = (_cpu.State.CWP - 1 + _cpu.State.NWindows) % _cpu.State.NWindows;
        _cpu.State.WIM = 1u << nextCWP;

        // SAVE %g0, %g0, %g0
        Execute(0x81E00000);

        Assert.That((_cpu.State.TBR >> 4) & 0xFF, Is.EqualTo(0x05)); // window_overflow
    }

    [Test]
    public void WindowUnderflow_OnRESTORE()
    {
        int nextCWP = (_cpu.State.CWP + 1) % _cpu.State.NWindows;
        _cpu.State.WIM = 1u << nextCWP;

        // RESTORE %g0, %g0, %g0
        Execute(0x81E80000);

        Assert.That((_cpu.State.TBR >> 4) & 0xFF, Is.EqualTo(0x06)); // window_underflow
    }

    [Test]
    public void Trap_JumpsToTBR()
    {
        _cpu.State.TBR = 0x00040000; // TBA

        Execute(EncodeTicc(ConditionCodes.COND_A, 0, 1));

        // PC should be TBR (with TT set)
        uint expectedTBR = 0x00040000 | (0x81u << 4); // TBA | (0x80+1)<<4
        Assert.That(_cpu.State.PC, Is.EqualTo(expectedTBR));
        Assert.That(_cpu.State.NPC, Is.EqualTo(expectedTBR + 4));
    }

    [Test]
    public void DoubleTrap_HaltsProcessor()
    {
        // Disable traps first
        _cpu.State.PSR &= ~CpuState.PSR_ET;

        // Try to trap - should halt (error mode)
        ExceptionHandling.Trap32(ref _cpu.State, 0x02);

        Assert.That(_cpu.State.HaltedFlag, Is.EqualTo(1));
    }
}
