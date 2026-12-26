//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Reflection;
using RetroCore.CPU.Base.Registers;
using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// The CSR group of the debugger register view: which CSRs it shows and what an edit does.
/// </summary>
[TestFixture]
public class CpuRiscVRegisterViewTests : CpuRiscVTestFixture
{
    private const uint NOP = 0x00000013;

    private RiscVRegisters Regs => _cpu.Registers;

    [Test]
    public void CsrGroup_ShowsEveryCsrThatHoldsState()
    {
        string[] expected =
        {
            "mstatus", "mtvec", "mepc", "mcause", "mtval", "mie", "mip", "mscratch", "mhartid", "misa",
            "priv", "mcounteren", "mcountinhibit", "mcycle", "minstret", "mvendorid", "marchid", "mimpid",
        };
        Dictionary<string, RegisterAttribute> shown = CsrGroup();
        for (int i = 0; i < expected.Length; i++)
            Assert.That(shown.ContainsKey(expected[i]), Is.True, expected[i]);
        Assert.That(shown.Count, Is.EqualTo(expected.Length), "no CSR shown twice or unexpected");
    }

    [TestCase("misa")]
    [TestCase("mip")]
    [TestCase("mhartid")]
    [TestCase("priv")]
    [TestCase("mvendorid")]
    public void ReadOnlyCsrs_AreMarkedReadOnly(string name)
    {
        Assert.That(CsrGroup()[name].IsReadOnly, Is.True);
    }

    [Test]
    public void EditingMisa_ChangesNothing()
    {
        ulong before = Regs.MIsa;
        Regs.MIsa = 0;
        Assert.That(Regs.MIsa, Is.EqualTo(before));
    }

    [Test]
    public void EditingMcycleAndMinstret_SetsThemAndTheNextInstructionStillCounts()
    {
        // A debugger write is not an instruction, so it must not take the next instruction's count.
        Regs.MCycle = 100;
        Regs.MInstret = 0x1_0000_0000ul;
        LoadAndExecute(NOP);
        Assert.That(Regs.MCycle, Is.EqualTo(101ul));
        Assert.That(Regs.MInstret, Is.EqualTo(0x1_0000_0001ul));
    }

    [Test]
    public void EditingMcountinhibit_AppliesToTheNextInstruction()
    {
        Regs.MCountInhibit = 0b101;   // CY and IR
        LoadAndExecute(NOP);
        Assert.That(Regs.MCycle, Is.EqualTo(0ul));
        Assert.That(Regs.MInstret, Is.EqualTo(0ul));
        Assert.That(Regs.State.Csrs.CounterWritten, Is.EqualTo((byte)0));
    }

    [Test]
    public void Priv_FollowsThePrivilegeMode()
    {
        Assert.That(Regs.Priv, Is.EqualTo(CpuStateRiscV.PRIV_M));
        Regs.State.PrivMode = CpuStateRiscV.PRIV_U;
        Assert.That(Regs.Priv, Is.EqualTo(CpuStateRiscV.PRIV_U));
    }

    [Test]
    public void PmpGroup_ShowsAll16CfgAnd64AddrCsrs()
    {
        Dictionary<string, RegisterAttribute> shown = Group("PMP");
        for (int i = 0; i < 16; i++)
            Assert.That(shown.ContainsKey("pmpcfg" + i), Is.True, "pmpcfg" + i);
        for (int i = 0; i < 64; i++)
            Assert.That(shown.ContainsKey("pmpaddr" + i), Is.True, "pmpaddr" + i);
        Assert.That(shown.Count, Is.EqualTo(80));
    }

    [Test]
    public void EditingPmp_GoesToTheCsrs_AndALockedEntryIgnoresIt()
    {
        Regs.PmpAddr63 = 0x1234;
        Regs.PmpCfg15 = (uint)(CSRFile.PMP_L | CSRFile.PMP_A_NA4 | CSRFile.PMP_R) << 24;   // entry 63
        Regs.PmpAddr63 = 0x5678;
        Assert.That(Regs.State.Csrs.Read(CSRFile.PMPADDR0 + 63), Is.EqualTo(0x1234u));
        Assert.That(Regs.PmpCfg15, Is.EqualTo(0x91u << 24), "L | NA4 | R in the top byte");
    }

    [Test]
    public void TriggerGroup_ShowsTdata1AndTdata2_EditsAreMadeLegal()
    {
        Dictionary<string, RegisterAttribute> shown = Group("Trigger");
        Assert.That(shown.Count, Is.EqualTo(2));
        Assert.That(shown.ContainsKey("tdata1") && shown.ContainsKey("tdata2"), Is.True);

        Regs.Tdata2 = 0x8000_0000;
        Regs.Tdata1 = 0x6000_1044;   // type 6 and action 1 are not supported
        Assert.That(Regs.Tdata1, Is.EqualTo(0x2000_0044u));
        Assert.That(Regs.State.Csrs.Read(CSRFile.TDATA2), Is.EqualTo(0x8000_0000u));
    }

    [Test]
    public void FloatGroup_ShowsTheFRegistersByAbiName_AndFcsr()
    {
        string[] expected =
        {
            "ft0", "ft1", "ft2", "ft3", "ft4", "ft5", "ft6", "ft7", "fs0", "fs1",
            "fa0", "fa1", "fa2", "fa3", "fa4", "fa5", "fa6", "fa7",
            "fs2", "fs3", "fs4", "fs5", "fs6", "fs7", "fs8", "fs9", "fs10", "fs11",
            "ft8", "ft9", "ft10", "ft11", "fflags", "frm", "fcsr",
        };
        Dictionary<string, RegisterAttribute> shown = Group("Float");
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.That(shown.ContainsKey(expected[i]), Is.True, expected[i]);
            Assert.That(shown[expected[i]].DisplayOrder, Is.EqualTo(i), expected[i] + ": f" + i + " in register order");
        }
        Assert.That(shown.Count, Is.EqualTo(expected.Length));
    }

    [Test]
    public void FloatRegisters_ReadTheFRegistersAndFcsr_OnAHartWithFAndD()
    {
        CpuRiscV cpu = new CpuRiscV(new TestBus(64 * 1024), Xlen.Rv64, IsaExtensions.F | IsaExtensions.D);
        RiscVRegisters regs = cpu.Registers;
        cpu.State.F10 = 0x3FD5_5555_5555_5555ul;    // 1/3 as a double, in fa0
        cpu.State.F31 = 0xFFFF_FFFF_3EAA_AAABul;    // 1/3 as a single, NaN-boxed, in ft11
        cpu.State.Csrs.Fflags = 0x01;               // NX
        cpu.State.Csrs.Frm = 3;                     // RUP
        Assert.That(regs.Fa0, Is.EqualTo(0x3FD5_5555_5555_5555ul));
        Assert.That(regs.Ft11, Is.EqualTo(0xFFFF_FFFF_3EAA_AAABul));
        Assert.That(regs.FFlags, Is.EqualTo((byte)0x01));
        Assert.That(regs.FRm, Is.EqualTo((byte)3));
        Assert.That(regs.FCsr, Is.EqualTo(0x61u), "frm 3 in bits 7:5, NX in bit 0");

        // A debugger write sets the fields; it is not an instruction, so mstatus.FS stays Off.
        regs.FCsr = 0x8A;                           // frm 4 (RMM), DZ | OF
        Assert.That(cpu.State.Csrs.Frm, Is.EqualTo((byte)4));
        Assert.That(cpu.State.Csrs.Fflags, Is.EqualTo((byte)0x0A));
        Assert.That(cpu.State.Csrs.Mstatus & CSRFile.MSTATUS_FS, Is.EqualTo(0u));
        regs.Fs0 = 0x4000_0000_0000_0000ul;          // 2.0
        Assert.That(cpu.State.F8, Is.EqualTo(0x4000_0000_0000_0000ul), "fs0 is f8");
    }

    [Test]
    public void FloatRegisters_ReadZero_AndIgnoreWrites_WithoutF()
    {
        // The fixture's hart is RV32I: no F.
        Regs.Fa0 = 0x1234;
        Regs.FCsr = 0xFF;
        Assert.That(Regs.Fa0, Is.EqualTo(0ul));
        Assert.That(Regs.FCsr, Is.EqualTo(0u));
        Assert.That(Regs.State.F10, Is.EqualTo(0ul));
    }

    private static Dictionary<string, RegisterAttribute> CsrGroup() => Group("CSR");

    private static Dictionary<string, RegisterAttribute> Group(string group)
    {
        Dictionary<string, RegisterAttribute> found = new Dictionary<string, RegisterAttribute>();
        PropertyInfo[] props = typeof(RiscVRegisters).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        for (int i = 0; i < props.Length; i++)
        {
            RegisterAttribute? attr = props[i].GetCustomAttribute<RegisterAttribute>();
            if (attr != null && attr.Group == group) found.Add(attr.Name!, attr);
        }
        return found;
    }
}
