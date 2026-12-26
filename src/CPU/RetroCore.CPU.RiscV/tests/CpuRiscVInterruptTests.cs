//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>Trap + interrupt round-trip tests (ECALL → mtvec → MRET).</summary>
[TestFixture]
public class CpuRiscVInterruptTests : CpuRiscVTestFixture
{
    [Test]
    public void Ecall_Then_Mret_RoundTrips()
    {
        // mtvec = 0x100, write MRET at 0x100. ECALL at 0x0 should land at 0x100,
        // and MRET there should return to mepc.
        _cpu.Registers.State.Csrs.Write(CSRFile.MTVEC, 0x100);
        _bus.WriteMemory32(0x000, 0x73u);              // ECALL
        _bus.WriteMemory32(0x100, 0x30200073u);        // MRET
        _cpu.Registers.State.PC = 0x000;
        _cpu.ExecuteOne();                              // ECALL
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(0x100u));
        Assert.That(_cpu.Registers.State.Csrs.Read(CSRFile.MEPC), Is.EqualTo(0u));
        _cpu.ExecuteOne();                              // MRET
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(0u));
    }

    [Test]
    public void TimerInterrupt_ServicedWhenEnabled()
    {
        _cpu.Registers.State.Csrs.Write(CSRFile.MTVEC, 0x200);
        // Enable global + timer interrupt.
        _cpu.Registers.State.Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_MIE);
        _cpu.Registers.State.Csrs.Write(CSRFile.MIE, CSRFile.MIP_MTIP);
        // MTIP is read-only to software; the platform timer raises it.
        _cpu.Registers.State.Csrs.SetInterruptPending(CSRFile.MIP_MTIP);
        _bus.WriteMemory32(0, 0x13u);   // ADDI x0, x0, 0 — a NOP
        _cpu.Registers.State.PC = 0;
        _cpu.ExecuteOne();
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(0x200u),
            "PC should redirect to mtvec on pending timer interrupt.");
        Assert.That(_cpu.Registers.State.Csrs.Read(CSRFile.MCAUSE) & 0x80000000u, Is.Not.EqualTo(0u),
            "mcause bit 31 should be set (interrupt).");
    }

    [Test]
    public void DisabledInterrupt_NotServiced()
    {
        _cpu.Registers.State.Csrs.Write(CSRFile.MTVEC, 0x200);
        _cpu.Registers.State.Csrs.Write(CSRFile.MSTATUS, 0);   // MIE off
        _cpu.Registers.State.Csrs.Write(CSRFile.MIE, CSRFile.MIP_MTIP);
        _cpu.Registers.State.Csrs.SetInterruptPending(CSRFile.MIP_MTIP);
        _bus.WriteMemory32(0, 0x13u);
        _cpu.Registers.State.PC = 0;
        _cpu.ExecuteOne();
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(4u));
    }

    [Test]
    public void IllegalInstruction_RaisesTrap()
    {
        _cpu.Registers.State.Csrs.Write(CSRFile.MTVEC, 0x300);
        LoadAndExecute(0x0000007Fu);   // unknown opcode 0x7F
        Assert.That(_cpu.Registers.State.Csrs.Read(CSRFile.MCAUSE),
                    Is.EqualTo((uint)ExceptionCause.IllegalInstruction));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(0x300u));
    }

    [Test]
    public void Mret_RestoresPreviousPrivMode()
    {
        // Pretend the trap came from U-mode: MPP=00.
        _cpu.Registers.State.Csrs.Write(CSRFile.MEPC, 0x400);
        _cpu.Registers.State.Csrs.Write(CSRFile.MSTATUS, 0); // MPP = U
        _cpu.Registers.State.PrivMode = CpuStateRiscV.PRIV_M;
        LoadAndExecute(0x30200073u);   // MRET
        Assert.That(_cpu.Registers.State.PrivMode, Is.EqualTo(CpuStateRiscV.PRIV_U));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(0x400u));
    }
}
