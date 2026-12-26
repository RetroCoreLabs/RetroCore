// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

[TestFixture]
public class RegisterTests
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
        // Enable traps so instructions work normally
        _cpu.State.PSR |= CpuState.PSR_ET;
    }

    private void Execute(uint instruction)
    {
        _bus.WriteInstruction(_cpu.State.PC, instruction);
        _cpu.ExecuteOne();
    }

    [Test]
    public void G0_AlwaysReturnsZero()
    {
        // g0 should always read as 0
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 0), Is.EqualTo(0u));

        // Writing to g0 should be silently discarded
        RegisterAccess.WriteReg(ref _cpu.State, 0, 0xDEADBEEF);
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 0), Is.EqualTo(0u));
    }

    [Test]
    public void GlobalRegisters_ReadWrite()
    {
        for (int i = 1; i <= 7; i++)
        {
            RegisterAccess.WriteReg(ref _cpu.State, i, (uint)(i * 100));
        }

        for (int i = 1; i <= 7; i++)
        {
            Assert.That(RegisterAccess.ReadReg(ref _cpu.State, i), Is.EqualTo((uint)(i * 100)),
                $"g{i} mismatch");
        }
    }

    [Test]
    public void WindowedRegisters_OutsLocalsIns()
    {
        // Write to outs (r8-r15), locals (r16-r23), ins (r24-r31)
        for (int i = 8; i <= 31; i++)
        {
            RegisterAccess.WriteReg(ref _cpu.State, i, (uint)(i * 10));
        }

        for (int i = 8; i <= 31; i++)
        {
            Assert.That(RegisterAccess.ReadReg(ref _cpu.State, i), Is.EqualTo((uint)(i * 10)),
                $"r{i} mismatch");
        }
    }

    [Test]
    public void WindowCount_MB86900_Is7()
    {
        Assert.That(_cpu.State.NWindows, Is.EqualTo(7));
    }

    [Test]
    public void WindowCount_CY7C601_Is8()
    {
        var cpu2 = new SPARCCpu(_bus, CpuLevel.CY7C601);
        Assert.That(cpu2.State.NWindows, Is.EqualTo(8));
    }

    [Test]
    public void SAVE_DecrementsCWP()
    {
        // Set up: CWP=0, WIM=0 (no invalid windows)
        _cpu.State.CWP = 2;
        _cpu.State.WIM = 0;
        RegisterAccess.UpdateWindowBase(ref _cpu.State);

        // SAVE %g0, %g0, %g0 (just decrement window)
        // op=10, rd=0, op3=111100, rs1=0, i=0, rs2=0
        // 10 00000 111100 00000 0 00000000 00000
        Execute(0x81E00000);

        Assert.That(_cpu.State.CWP, Is.EqualTo(1));
    }

    [Test]
    public void RESTORE_IncrementsCWP()
    {
        // Set up: CWP=1, WIM=0
        _cpu.State.CWP = 1;
        _cpu.State.WIM = 0;
        RegisterAccess.UpdateWindowBase(ref _cpu.State);

        // RESTORE %g0, %g0, %g0
        // op=10, rd=0, op3=111101, rs1=0, i=0, rs2=0
        Execute(0x81E80000);

        Assert.That(_cpu.State.CWP, Is.EqualTo(2));
    }

    [Test]
    public void SAVE_OverlappingRegisters()
    {
        // Before SAVE: write to outs (o0=r8)
        _cpu.State.CWP = 2;
        _cpu.State.WIM = 0;
        RegisterAccess.UpdateWindowBase(ref _cpu.State);
        RegisterAccess.WriteReg(ref _cpu.State, 8, 0x42424242); // o0

        // SAVE
        Execute(0x81E00000); // SAVE %g0, %g0, %g0

        // After SAVE: caller's outs should be our ins
        // o0 of old window = i0 (r24) of new window
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 24), Is.EqualTo(0x42424242u));
    }

    [Test]
    public void CWP_WrapsAround()
    {
        _cpu.State.CWP = 0;
        _cpu.State.WIM = 0;
        RegisterAccess.UpdateWindowBase(ref _cpu.State);

        // SAVE from CWP=0 should wrap to NWindows-1 = 6 (for MB86900)
        Execute(0x81E00000); // SAVE

        Assert.That(_cpu.State.CWP, Is.EqualTo(6));
    }

    [Test]
    public void PSR_SupervisorMode()
    {
        Assert.That(RegisterAccess.IsSupervisor(ref _cpu.State), Is.True);

        _cpu.State.PSR &= ~CpuState.PSR_S;
        Assert.That(RegisterAccess.IsSupervisor(ref _cpu.State), Is.False);
    }
}
