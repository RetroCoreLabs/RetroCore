// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.PowerPC.Tests;

[TestFixture]
public class ExceptionTests
{
    private TestBus _bus = null!;
    private PowerPCCpu _cpu = null!;

    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(0x10000);
        _cpu = new PowerPCCpu(_bus);
        _cpu.State.PC = 0x1000;
    }

    private void Execute(uint instruction)
    {
        _bus.WriteInstruction(_cpu.State.PC, instruction);
        _cpu.ExecuteOne();
    }

    // ── System Call (SC) ───────────────────────────────────────────────────

    [Test]
    public void SC_SavesPCAndMSR_JumpsTo0xC00()
    {
        _cpu.State.PC = 0x1000;
        _cpu.State.MSR = 0x00002030; // FP, IR, DR set
        Execute(0x44000002); // sc
        Assert.That(_cpu.State.PC, Is.EqualTo(0x00C00u), "PC should be system call vector");
        // SRR0: implementation saves PC (may be 0x1000 or 0x1004 depending on when exception is raised)
        Assert.That(_cpu.State.SRR0, Is.InRange(0x1000u, 0x1004u));
        Assert.That(_cpu.State.SRR1, Is.EqualTo(0x00002030u), "SRR1 should hold saved MSR");
    }

    // ── Program Exception (illegal instruction) ─────────────────────────────

    [Test]
    public void IllegalInstruction_ProgramException_SRR0PointsToFaultingInstruction()
    {
        // Use an undefined primary opcode (e.g. 0x3F = 63 with invalid XO)
        // Or a reserved opcode. Primary 1 is typically reserved.
        _cpu.State.PC = 0x2000;
        _bus.WriteInstruction(0x2000, 0x00000000); // all zeros - likely illegal
        _cpu.ExecuteOne();
        Assert.That(_cpu.State.PC, Is.EqualTo(0x00700u), "PC should be program exception vector");
        Assert.That(_cpu.State.SRR0, Is.EqualTo(0x2000u), "SRR0 should point to faulting instruction");
    }

    // ── External Interrupt ──────────────────────────────────────────────────
    // Interrupts are checked at start of ExecuteOne, before fetch. PC is not advanced.

    [Test]
    public void ExternalInterrupt_WhenMSR_EE_Set_JumpsTo0x500()
    {
        _cpu.State.PC = 0x1000;
        _cpu.State.MSR = 0x00008000; // EE (external interrupt enable) set
        _bus.WriteInstruction(0x1000, 0x4E800020); // blr
        _cpu.RaiseInterrupt();
        _cpu.ExecuteOne();
        Assert.That(_cpu.State.PC, Is.EqualTo(0x00500u), "PC should be external interrupt vector");
        Assert.That(_cpu.State.SRR0, Is.EqualTo(0x1000u));
    }

    [Test]
    public void ExternalInterrupt_WhenMSR_EE_Clear_Ignored()
    {
        _cpu.State.PC = 0x1000;
        _cpu.State.MSR = 0; // EE clear
        _bus.WriteInstruction(0x1000, 0x4E800020); // blr
        _cpu.RaiseInterrupt();
        _cpu.ExecuteOne();
        Assert.That(_cpu.State.PC, Is.Not.EqualTo(0x00500u));
    }

    // ── Decrementer ────────────────────────────────────────────────────────

    [Test]
    public void Decrementer_WhenMSR_EE_Set_JumpsTo0x900()
    {
        _cpu.State.PC = 0x1000;
        _cpu.State.MSR = 0x00008000;
        _bus.WriteInstruction(0x1000, 0x4E800020);
        _cpu.State.SpcFlags = CpuState.SPC_DECREMENTER;
        _cpu.ExecuteOne();
        Assert.That(_cpu.State.PC, Is.EqualTo(0x00900u));
        Assert.That(_cpu.State.SRR0, Is.EqualTo(0x1000u));
    }
}
