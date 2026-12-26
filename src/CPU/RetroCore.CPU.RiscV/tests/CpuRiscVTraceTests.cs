//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// The instruction trace: PC, word, disassembly, changed registers, traps and interrupts.
/// </summary>
[TestFixture]
public class CpuRiscVTraceTests : CpuRiscVTestFixture
{
    private const uint MtvecBase = 0x800;
    private const uint NOP = 0x00000013;
    private const uint ECALL = 0x00000073;

    private readonly List<string> _lines = new List<string>();

    public override void SetUp()
    {
        base.SetUp();
        _lines.Clear();
        _cpu.Registers.State.Csrs.Write(CSRFile.MTVEC, MtvecBase);
        _cpu.OnTraceLine += line => _lines.Add(line);
        _cpu.Tracer = _cpu.CreateDisassemblyTracer();
        _cpu.TracingEnabled = true;
    }

    [Test]
    public void CreateDisassemblyTracer_IsTheRiscVTracer()
    {
        Assert.That(_cpu.Tracer, Is.InstanceOf<RiscVTracer>());
    }

    [Test]
    public void Line_HasPcWordDisassemblyAndTheChangedRegisterOnly()
    {
        SetX(6, 0x1234);                          // t1: unchanged, must not appear
        Step(0x40, EncI(0x13, 5, 0, 0, 5));       // addi t0, zero, 5 = 0x00500293

        Assert.That(_lines.Count, Is.EqualTo(1));
        string line = _lines[0];
        Assert.That(line, Does.StartWith("00000040  00500293  addi"));
        Assert.That(line, Does.EndWith("t0=00000005"));
        Assert.That(line, Does.Not.Contain("t1="));
        Assert.That(line, Does.Not.Contain("trap"));
    }

    [Test]
    public void Nop_ShowsNoRegisters()
    {
        Step(0x40, NOP);
        Assert.That(_lines[0], Does.Not.Contain("="));
    }

    [Test]
    public void TrappingInstruction_ShowsTheTrap()
    {
        Step(0x40, 0x0000007Fu);   // not an instruction
        Assert.That(_lines[0], Does.StartWith("00000040  0000007F"));
        Assert.That(_lines[0], Does.EndWith("trap mcause=00000002 mtval=0000007F pc=00000800"));
    }

    [Test]
    public void EcallFromUser_ShowsTheTrapAndThePrivilegeChange()
    {
        // U-mode reaches no memory until PMP grants it: entry 0, NAPOT over everything, RWX.
        CSRFile csrs = _cpu.Registers.State.Csrs;
        csrs.Write(CSRFile.PMPADDR0, 0xFFFFFFFF);
        csrs.Write(CSRFile.PMPCFG0, (uint)(CSRFile.PMP_A_NAPOT | CSRFile.PMP_R | CSRFile.PMP_W | CSRFile.PMP_X));
        _cpu.Registers.State.PrivMode = CpuStateRiscV.PRIV_U;
        Step(0x40, ECALL);
        Assert.That(_lines[0], Does.EndWith("trap mcause=00000008 mtval=00000000 pc=00000800 priv=M"));
    }

    [Test]
    public void Interrupt_StartsTheNextLine()
    {
        CSRFile csrs = _cpu.Registers.State.Csrs;
        _bus.WriteMemory32(MtvecBase, NOP);
        csrs.Write(CSRFile.MIE, CSRFile.MIP_MTIP);
        csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_MIE);
        csrs.SetInterruptPending(CSRFile.MIP_MTIP);

        _cpu.Registers.State.PC = 0x40;
        _cpu.ExecuteOne();                        // takes the interrupt: no instruction, no line
        Assert.That(_lines.Count, Is.EqualTo(0));

        csrs.ClearInterruptPending(CSRFile.MIP_MTIP);
        _cpu.ExecuteOne();                        // the handler's first instruction
        Assert.That(_lines.Count, Is.EqualTo(1));
        Assert.That(_lines[0], Does.StartWith("interrupt mcause=80000007 mepc=00000040 | 00000800  00000013"));

        _cpu.Registers.State.PC = MtvecBase;
        _cpu.ExecuteOne();                        // reported once only
        Assert.That(_lines[1], Does.Not.Contain("interrupt"));
    }

    private void Step(uint pc, uint word)
    {
        _bus.WriteMemory32(pc, word);
        _cpu.Registers.State.PC = pc;
        _cpu.ExecuteOne();
    }
}
