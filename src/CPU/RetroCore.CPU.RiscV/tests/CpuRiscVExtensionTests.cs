//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// One flag per extension: each one switches its instructions and CSRs on alone,
/// and an extension that is not implemented cannot be asked for.
/// </summary>
[TestFixture]
public class CpuRiscVExtensionTests : CpuRiscVTestFixture
{
    private const uint SYSTEM = 0x73;
    private const uint ILLEGAL_INSTRUCTION = 2;

    // ── Construction ───────────────────────────────────────────

    [TestCase(CpuLevel.RV32GC)]
    [TestCase(CpuLevel.RV64GC)]
    public void Preset_Gc_Builds_WithFAndD(CpuLevel level)
    {
        // Before F and D existed these presets threw rather than being quietly reduced to IMAC.
        CpuRiscV cpu = new CpuRiscV(new TestBus(4096), level);
        Assert.That(cpu.EnabledExtensions & (IsaExtensions.F | IsaExtensions.D), Is.EqualTo(IsaExtensions.F | IsaExtensions.D));
    }

    [Test]
    public void D_WithoutF_Throws()
    {
        // The D chapter: "The D extension depends on the F extension."
        Assert.Throws<ArgumentException>(() => new CpuRiscV(new TestBus(4096), IsaExtensions.M | IsaExtensions.D));
    }

    [TestCase(CpuLevel.RV32IMA)]
    [TestCase(CpuLevel.RV32IMAC)]
    [TestCase(CpuLevel.RV64IMAC)]
    public void Preset_WithA_Builds(CpuLevel level)
    {
        CpuRiscV cpu = new CpuRiscV(new TestBus(4096), level);
        Assert.That(cpu.EnabledExtensions & IsaExtensions.A, Is.EqualTo(IsaExtensions.A));
    }

    [TestCase(IsaExtensions.Zicond)]
    [TestCase(IsaExtensions.Zbc)]
    [TestCase(IsaExtensions.V)]
    [TestCase(IsaExtensions.H)]
    public void Flag_NotImplemented_Throws(IsaExtensions extension)
    {
        NotSupportedException ex = Assert.Throws<NotSupportedException>(
            () => new CpuRiscV(new TestBus(4096), IsaExtensions.M | extension))!;
        Assert.That(ex.Message, Does.Contain(extension.ToString()));
    }

    [Test]
    public void Preset_Base_IsZifenceiZicntrZihpm()
    {
        Assert.That(CpuLevel.RV32I_MAFD_None.ToExtensions(),
            Is.EqualTo(IsaExtensions.Zifencei | IsaExtensions.Zicntr | IsaExtensions.Zihpm));
        Assert.That(CpuLevel.RV32IM.ToExtensions(),
            Is.EqualTo(IsaExtensions.M | IsaExtensions.Zifencei | IsaExtensions.Zicntr | IsaExtensions.Zihpm));
    }

    [Test]
    public void Preset_Gc_NamesEveryLetter()
    {
        IsaExtensions gc = CpuLevel.RV32GC.ToExtensions();
        IsaExtensions letters = IsaExtensions.M | IsaExtensions.A | IsaExtensions.F | IsaExtensions.D | IsaExtensions.C;
        Assert.That(gc & letters, Is.EqualTo(letters));
    }

    [Test]
    public void FlagConstructor_KeepsExactlyThoseFlags_AndHasNoPreset()
    {
        CpuRiscV cpu = new CpuRiscV(new TestBus(4096), IsaExtensions.Zicntr);
        Assert.That(cpu.EnabledExtensions, Is.EqualTo(IsaExtensions.Zicntr));
        Assert.That(cpu.Level, Is.Null);
        Assert.That(_cpu.Level, Is.EqualTo(CpuLevel.RV32I_MAFD_None));
    }

    // ── misa ───────────────────────────────────────────────────

    [Test]
    public void Misa_ComesFromTheFlags()
    {
        // MXL = 1 (RV32), I and U; Z extensions have no letter.
        uint baseMisa = (1u << 30) | (1u << ('I' - 'A')) | (1u << ('U' - 'A'));
        Assert.That(Build(IsaExtensions.None).Registers.State.Csrs.Read(CSRFile.MISA), Is.EqualTo(baseMisa));
        Assert.That(Build(IsaExtensions.Implemented).Registers.State.Csrs.Read(CSRFile.MISA),
            Is.EqualTo(baseMisa | (1u << ('M' - 'A')) | (1u << ('A' - 'A')) | (1u << ('C' - 'A')) | (1u << ('S' - 'A'))
                       | (1u << ('F' - 'A')) | (1u << ('D' - 'A'))));
    }

    // ── Zifencei ───────────────────────────────────────────────

    [Test]
    public void FenceI_WithoutZifencei_IsIllegal()
    {
        CpuRiscV cpu = Build(IsaExtensions.None);
        Step(cpu, EncI(0x0F, 0, 0b001, 0, 0));
        Assert.That(cpu.Registers.State.Csrs.Read(CSRFile.MCAUSE), Is.EqualTo(ILLEGAL_INSTRUCTION));
    }

    [Test]
    public void FenceI_WithZifencei_Runs()
    {
        CpuRiscV cpu = Build(IsaExtensions.Zifencei);
        Step(cpu, EncI(0x0F, 0, 0b001, 0, 0));
        Assert.That(cpu.Registers.State.PC, Is.EqualTo(4ul));
    }

    // ── Zicntr ─────────────────────────────────────────────────

    [TestCase(CSRFile.CYCLE)]
    [TestCase(CSRFile.CYCLEH)]
    [TestCase(CSRFile.INSTRET)]
    [TestCase(CSRFile.INSTRETH)]
    public void CounterShadow_WithoutZicntr_IsIllegal(ushort csr)
    {
        CpuRiscV cpu = Build(IsaExtensions.None);
        Step(cpu, CsrRead(5, csr));
        Assert.That(cpu.Registers.State.Csrs.Read(CSRFile.MCAUSE), Is.EqualTo(ILLEGAL_INSTRUCTION));
        Assert.That(cpu.Registers.State.Csrs.TryRead(csr, out ulong value), Is.False);
        Assert.That(value, Is.EqualTo(0u));
    }

    [TestCase(CSRFile.CYCLE)]
    [TestCase(CSRFile.INSTRET)]
    public void CounterShadow_WithZicntr_ReadsTheMachineCounter(ushort csr)
    {
        CpuRiscV cpu = Build(IsaExtensions.Zicntr);
        cpu.Registers.State.Csrs.Mcycle = 0x1234;
        cpu.Registers.State.Csrs.Minstret = 0x1234;
        Step(cpu, CsrRead(5, csr));
        Assert.That(cpu.Registers.State.PC, Is.EqualTo(4ul));
        Assert.That((uint)cpu.Registers.State.X5, Is.EqualTo(0x1234u));
    }

    [Test]
    public void MachineCounters_ExistWithoutZicntr()
    {
        CpuRiscV cpu = Build(IsaExtensions.None);
        Assert.That(cpu.Registers.State.Csrs.TryRead(CSRFile.MCYCLE, out _), Is.True);
        Assert.That(cpu.Registers.State.Csrs.TryRead(CSRFile.MINSTRETH, out _), Is.True);
    }

    // ── Zihpm ──────────────────────────────────────────────────

    [TestCase(0xC03)]
    [TestCase(0xC1F)]
    [TestCase(0xC83)]
    [TestCase(0xC9F)]
    public void HpmCounter_ExistsOnlyWithZihpm(int csr)
    {
        Assert.That(Build(IsaExtensions.None).Registers.State.Csrs.TryRead(csr, out _), Is.False);
        Assert.That(Build(IsaExtensions.Zihpm).Registers.State.Csrs.TryRead(csr, out ulong value), Is.True);
        Assert.That(value, Is.EqualTo(0u));
    }

    [Test]
    public void MachineHpmCounter_ExistsWithoutZihpm()
    {
        Assert.That(Build(IsaExtensions.None).Registers.State.Csrs.TryRead(0xB03, out _), Is.True);
    }

    [Test]
    public void HpmCounters_Default_NoneHoldAWrite()
    {
        CSRFile csrs = Build(IsaExtensions.Zihpm).Registers.State.Csrs;
        csrs.Write(0xB03, 0x1234);
        csrs.Write(CSRFile.MCOUNTINHIBIT, 0xFFFF_FFFF);
        Assert.That(csrs.Read(0xB03), Is.EqualTo(0u));
        Assert.That(csrs.Read(CSRFile.MCOUNTINHIBIT), Is.EqualTo(0b101u), "only CY and IR");
    }

    [Test]
    public void HpmCounters_Configured_HoldWhatIsWrittenAndNeverCount()
    {
        CpuRiscV cpu = Build(IsaExtensions.Zihpm);
        cpu.HpmCounters = 16;
        CSRFile csrs = cpu.Registers.State.Csrs;

        csrs.Write(0xB03, 0x1111_2222);                 // mhpmcounter3, low half on RV32
        csrs.Write(0xB83, 0x3333_4444);                 // mhpmcounter3h
        csrs.Write(0xB12, 0x5555_6666);                 // mhpmcounter18, the last that exists
        csrs.Write(0xB13, 0x7777_8888);                 // mhpmcounter19 does not exist
        Step(cpu, 0x0000_0013);                          // NOP: the counters do not move

        Assert.That(csrs.Read(0xB03), Is.EqualTo(0x1111_2222u));
        Assert.That(csrs.Read(0xB83), Is.EqualTo(0x3333_4444u));
        Assert.That(csrs.Read(0xC03), Is.EqualTo(0x1111_2222u), "hpmcounter3 shadows it");
        Assert.That(csrs.Read(0xC83), Is.EqualTo(0x3333_4444u), "hpmcounter3h shadows it");
        Assert.That(csrs.Read(0xB12), Is.EqualTo(0x5555_6666u));
        Assert.That(csrs.Read(0xB13), Is.EqualTo(0u));
        Assert.That(csrs.Read(0x323), Is.EqualTo(0u), "mhpmevent3: no event exists");

        csrs.Write(CSRFile.MCOUNTINHIBIT, 0xFFFF_FFFF);
        Assert.That(csrs.Read(CSRFile.MCOUNTINHIBIT), Is.EqualTo(0x0007_FFFDu), "CY, IR and HPM3-18");
    }

    [Test]
    public void HpmCounters_KeptAcrossReset_ValuesCleared()
    {
        CpuRiscV cpu = Build(IsaExtensions.Zihpm);
        cpu.HpmCounters = 4;
        cpu.Registers.State.Csrs.Write(0xB03, 7);
        cpu.Reset();
        CSRFile csrs = cpu.Registers.State.Csrs;
        Assert.That(csrs.Read(0xB03), Is.EqualTo(0u), "cleared by reset");
        csrs.Write(0xB06, 9);
        Assert.That(csrs.Read(0xB06), Is.EqualTo(9u), "counter 6 still exists");
        csrs.Write(0xB07, 9);
        Assert.That(csrs.Read(0xB07), Is.EqualTo(0u), "counter 7 does not");
    }

    [TestCase(-1)]
    [TestCase(30)]
    public void HpmCounters_OutOfRange_Throws(int counters)
    {
        CpuRiscV cpu = Build(IsaExtensions.Zihpm);
        Assert.Throws<ArgumentOutOfRangeException>(() => cpu.HpmCounters = counters);
    }

    // ── Helpers ────────────────────────────────────────────────

    private static CpuRiscV Build(IsaExtensions extensions)
    {
        CpuRiscV cpu = new CpuRiscV(new TestBus(64 * 1024), extensions);
        cpu.Reset();
        cpu.Registers.State.Csrs.Write(CSRFile.MTVEC, 0x1000);
        return cpu;
    }

    private static void Step(CpuRiscV cpu, uint instruction)
    {
        cpu.Bus.WriteMemory32(0, instruction);
        cpu.Registers.State.PC = 0;
        cpu.ExecuteOne();
    }

    // csrrs rd, csr, x0: a read that never writes.
    private static uint CsrRead(uint rd, int csr) => EncI(SYSTEM, rd, 0b010, 0, csr);
}
