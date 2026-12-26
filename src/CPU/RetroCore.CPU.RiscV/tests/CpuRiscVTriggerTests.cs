//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// The one Sdtrig trigger (mcontrol, type 2), and the RetroCore debugger breakpoint check.
/// </summary>
/// <remarks>
/// Expected values come from the Debug spec's Sdtrig chapter and mcontrol register: the
/// enumeration steps, the WARL rules, timing "before" (mepc holds the instruction), mtval
/// holding the address that fired, the re-entrancy rule for M-mode with MIE = 0, and the
/// priority table (trigger above misaligned and access faults). The official
/// rv32mi-p-breakpoint test covers execute, load and store in M-mode.
/// </remarks>
[TestFixture]
public class CpuRiscVTriggerTests : CpuRiscVTestFixture
{
    private const uint Code = 0x40;
    private const uint MtvecBase = 0x1000;
    private const uint LOAD = 0x03, STORE = 0x23, OP_IMM = 0x13;
    private const uint Mcontrol = CSRFile.MCONTROL_TYPE;

    private CSRFile Csrs => _cpu.Registers.State.Csrs;

    [SetUp]
    public override void SetUp()
    {
        base.SetUp();
        Csrs.Write(CSRFile.MTVEC, MtvecBase);
        Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_MIE);
    }

    // ── CSRs ─────────────────────────────────────────────────────────

    [Test]
    public void Enumeration_FindsExactlyOneMcontrolTrigger()
    {
        Csrs.Write(CSRFile.TSELECT, 0);
        Assert.That(Csrs.Read(CSRFile.TSELECT), Is.EqualTo(0u), "trigger 0 exists");
        Assert.That(Csrs.Read(CSRFile.TINFO), Is.EqualTo(0x0100_0004u), "version 1, type 2 only");
        Assert.That(Csrs.Read(CSRFile.TDATA1) >> 28, Is.EqualTo(2u), "type 2 after reset");
        Csrs.Write(CSRFile.TSELECT, 1);
        Assert.That(Csrs.Read(CSRFile.TSELECT), Is.EqualTo(0u), "1 does not read back: no trigger 1");
    }

    [Test]
    public void TriggerCsrs_AreMachineOnly_Tdata3AndTcontrolDoNotExist()
    {
        Assert.That(Csrs.TryAccess(CSRFile.TDATA1, CpuStateRiscV.PRIV_U, false, out _), Is.False);
        Assert.That(Csrs.TryAccess(CSRFile.TDATA1, CpuStateRiscV.PRIV_M, true, out _), Is.True);
        Assert.That(Csrs.TryAccess(0x7A3, CpuStateRiscV.PRIV_M, false, out _), Is.False, "tdata3");
        Assert.That(Csrs.TryAccess(0x7A5, CpuStateRiscV.PRIV_M, false, out _), Is.False, "tcontrol");
    }

    [TestCase(0x2000_0044u, 0x2000_0044u)]   // m + execute: what rv32mi-p-breakpoint writes
    [TestCase(0x0000_0000u, 0x2000_0000u)]   // writing 0 leaves a disabled type 2 trigger
    [TestCase(0xFFFF_FFFFu, 0x2010_004Fu)]   // type 2, hit, match 15 -> 0, m, u, execute, store, load; s and the rest 0
    [TestCase(0x2000_1041u, 0x2000_0041u)]   // action 1 (Debug Mode) is not supported: 0
    [TestCase(0x2000_0141u, 0x2000_0141u)]   // match 2 (greater or equal) is kept
    [TestCase(0x2000_00C1u, 0x2000_0041u)]   // match 1 (NAPOT) is not supported: 0
    [TestCase(0x2008_0041u, 0x2000_0041u)]   // select 1 (data) is not supported
    [TestCase(0x6000_0041u, 0x2000_0041u)]   // type 6 is not supported; type stays 2
    public void Tdata1_KeepsOnlyLegalValues(uint written, uint readBack)
    {
        Csrs.Write(CSRFile.TDATA1, written);
        Assert.That(Csrs.Read(CSRFile.TDATA1), Is.EqualTo(readBack));
    }

    [Test]
    public void WritingZero_Disarms()
    {
        Arm(CSRFile.MCONTROL_M | CSRFile.MCONTROL_LOAD, 0x300);
        Assert.That(Csrs.TriggerArm, Is.Not.EqualTo((byte)0));
        Csrs.Write(CSRFile.TDATA1, 0);
        Assert.That(Csrs.TriggerArm, Is.EqualTo((byte)0));
    }

    // ── Execute ──────────────────────────────────────────────────────

    [Test]
    public void Execute_FiresBeforeTheInstruction_MepcAndMtvalAreItsAddress()
    {
        Arm(CSRFile.MCONTROL_M | CSRFile.MCONTROL_EXECUTE, Code + 4);
        Run(Code, EncI(OP_IMM, 5, 0, 0, 1), EncI(OP_IMM, 6, 0, 0, 1));

        Assert.That(GetX(5), Is.EqualTo(1u), "the first instruction ran");
        Assert.That(GetX(6), Is.EqualTo(0u), "the matched one did not");
        AssertTrap(Code + 4, Code + 4);
        Assert.That(Csrs.Tdata1 & CSRFile.MCONTROL_HIT, Is.Not.EqualTo(0u), "hit is set");
    }

    [Test]
    public void Execute_InMModeWithMieClear_DoesNotFire()
    {
        Csrs.Write(CSRFile.MSTATUS, 0);
        Arm(CSRFile.MCONTROL_M | CSRFile.MCONTROL_EXECUTE, Code);
        Run(Code, EncI(OP_IMM, 5, 0, 0, 1));
        Assert.That(GetX(5), Is.EqualTo(1u));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)(Code + 4)));
    }

    [Test]
    public void Execute_RanksAboveTheInstructionAccessFault()
    {
        // U-mode with no PMP grant: the fetch would fault (cause 1), but the trigger comes first.
        Arm(CSRFile.MCONTROL_U | CSRFile.MCONTROL_EXECUTE, Code);
        _cpu.Registers.State.PrivMode = CpuStateRiscV.PRIV_U;
        Run(Code, EncI(OP_IMM, 5, 0, 0, 1));
        AssertTrap(Code, Code);
    }

    // ── Loads and stores ─────────────────────────────────────────────

    [Test]
    public void Load_MatchesAnyByteOfTheAccess_MtvalIsThatByte_RdUnchanged()
    {
        GrantAllToU();
        Arm(CSRFile.MCONTROL_U | CSRFile.MCONTROL_LOAD, 0x302);
        _bus.WriteMemory32(0x300, 0x11223344);
        SetX(5, 0x300);
        SetX(6, 0xABCD);
        _cpu.Registers.State.PrivMode = CpuStateRiscV.PRIV_U;

        Run(Code, EncI(LOAD, 6, 0b010, 5, 0));

        AssertTrap(Code, 0x302);
        Assert.That(GetX(6), Is.EqualTo(0xABCDu));
    }

    [Test]
    public void Store_FiresBeforeTheStore_NothingWritten()
    {
        Arm(CSRFile.MCONTROL_M | CSRFile.MCONTROL_STORE, 0x300);
        _bus.WriteMemory32(0x300, 0xCAFEF00D);
        SetX(5, 0x300);
        SetX(6, 0x12345678);

        Run(Code, EncS(STORE, 0b010, 5, 6, 0));

        AssertTrap(Code, 0x300);
        Assert.That(_bus.ReadMemory32(0x300), Is.EqualTo(0xCAFEF00Du));
    }

    [Test]
    public void LoadTrigger_IgnoresStores_StoreTrigger_IgnoresLoads()
    {
        Arm(CSRFile.MCONTROL_M | CSRFile.MCONTROL_LOAD, 0x300);
        SetX(5, 0x300);
        SetX(6, 0x12345678);
        Run(Code, EncS(STORE, 0b010, 5, 6, 0));
        Assert.That(_bus.ReadMemory32(0x300), Is.EqualTo(0x12345678u));

        Arm(CSRFile.MCONTROL_M | CSRFile.MCONTROL_STORE, 0x300);
        Run(Code, EncI(LOAD, 7, 0b010, 5, 0));
        Assert.That(GetX(7), Is.EqualTo(0x12345678u));
        Assert.That(Csrs.Read(CSRFile.MCAUSE), Is.EqualTo(0u), "no trap at all");
    }

    [Test]
    public void ModeBits_UOnlyTriggerIgnoresMMode()
    {
        Arm(CSRFile.MCONTROL_U | CSRFile.MCONTROL_LOAD, 0x300);
        SetX(5, 0x300);
        Run(Code, EncI(LOAD, 6, 0b010, 5, 0));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)(Code + 4)));
    }

    [Test]
    public void Load_MisalignedAccess_FiresOnceBeforeAnyByte()
    {
        Arm(CSRFile.MCONTROL_M | CSRFile.MCONTROL_LOAD, 0x104);
        SetX(5, 0x101);   // LW reads 0x101-0x104
        Run(Code, EncI(LOAD, 6, 0b010, 5, 0));
        AssertTrap(Code, 0x104);
    }

    [Test]
    public void Load_RanksAboveThePmpAccessFault()
    {
        GrantCodeOnlyToU();
        Arm(CSRFile.MCONTROL_U | CSRFile.MCONTROL_LOAD, 0x500);
        SetX(5, 0x500);
        _cpu.Registers.State.PrivMode = CpuStateRiscV.PRIV_U;
        Run(Code, EncI(LOAD, 6, 0b010, 5, 0));
        AssertTrap(Code, 0x500);
    }

    [TestCase(2u, 0x300u, 0x300u, true, 0x300u)]    // greater or equal: equal
    [TestCase(2u, 0x302u, 0x300u, true, 0x302u)]    // the top bytes reach tdata2
    [TestCase(2u, 0x304u, 0x300u, false, 0u)]
    [TestCase(3u, 0x304u, 0x300u, true, 0x300u)]    // less than
    [TestCase(3u, 0x300u, 0x300u, false, 0u)]
    public void Load_GreaterOrEqualAndLessThan(uint match, uint tdata2, uint address, bool fires, uint mtval)
    {
        Arm(CSRFile.MCONTROL_M | CSRFile.MCONTROL_LOAD | (match << 7), tdata2);
        SetX(5, address);
        Run(Code, EncI(LOAD, 6, 0b010, 5, 0));
        if (fires) AssertTrap(Code, mtval);
        else Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)(Code + 4)));
    }

    // ── More than one trigger ────────────────────────────────────────

    [Test]
    public void Enumeration_WithTwoTriggers_FindsTwo()
    {
        _cpu.Triggers = 2;
        Csrs.Write(CSRFile.TSELECT, 1);
        Assert.That(Csrs.Read(CSRFile.TSELECT), Is.EqualTo(1u), "trigger 1 exists");
        Assert.That(Csrs.Read(CSRFile.TINFO), Is.EqualTo(0x0100_0004u), "version 1, type 2 only");
        Assert.That(Csrs.Read(CSRFile.TDATA1) >> 28, Is.EqualTo(2u), "type 2");
        Csrs.Write(CSRFile.TSELECT, 2);
        Assert.That(Csrs.Read(CSRFile.TSELECT), Is.EqualTo(1u), "2 does not read back: no trigger 2");
    }

    [Test]
    public void TwoTriggers_EachKeepsItsOwnTdata1AndTdata2()
    {
        _cpu.Triggers = 2;
        Csrs.Write(CSRFile.TSELECT, 0);
        Arm(CSRFile.MCONTROL_M | CSRFile.MCONTROL_STORE, 0x300);
        Csrs.Write(CSRFile.TSELECT, 1);
        Arm(CSRFile.MCONTROL_M | CSRFile.MCONTROL_LOAD, 0x400);

        Assert.That(Csrs.Read(CSRFile.TDATA1), Is.EqualTo(Mcontrol | CSRFile.MCONTROL_M | CSRFile.MCONTROL_LOAD));
        Assert.That(Csrs.Read(CSRFile.TDATA2), Is.EqualTo(0x400u));
        Csrs.Write(CSRFile.TSELECT, 0);
        Assert.That(Csrs.Read(CSRFile.TDATA1), Is.EqualTo(Mcontrol | CSRFile.MCONTROL_M | CSRFile.MCONTROL_STORE));
        Assert.That(Csrs.Read(CSRFile.TDATA2), Is.EqualTo(0x300u));
    }

    [Test]
    public void TwoTriggers_TheOneThatMatchesFires_OnlyItsHitIsSet()
    {
        _cpu.Triggers = 2;
        Csrs.Write(CSRFile.TSELECT, 0);
        Arm(CSRFile.MCONTROL_M | CSRFile.MCONTROL_STORE, 0x400);   // a store trigger on the same address
        Csrs.Write(CSRFile.TSELECT, 1);
        Arm(CSRFile.MCONTROL_M | CSRFile.MCONTROL_LOAD, 0x400);
        SetX(5, 0x400);

        Run(Code, EncI(LOAD, 6, 0b010, 5, 0));

        AssertTrap(Code, 0x400);
        Assert.That(Csrs.TriggerTdata1[1] & CSRFile.MCONTROL_HIT, Is.Not.EqualTo(0ul), "trigger 1 hit");
        Assert.That(Csrs.TriggerTdata1[0] & CSRFile.MCONTROL_HIT, Is.EqualTo(0ul), "trigger 0 did not");
    }

    [Test]
    public void TwoTriggers_BothMatch_TheLowerNumberedFires()
    {
        _cpu.Triggers = 2;
        Csrs.Write(CSRFile.TSELECT, 0);
        Arm(CSRFile.MCONTROL_M | CSRFile.MCONTROL_LOAD, 0x402);
        Csrs.Write(CSRFile.TSELECT, 1);
        Arm(CSRFile.MCONTROL_M | CSRFile.MCONTROL_LOAD, 0x400);
        SetX(5, 0x400);

        Run(Code, EncI(LOAD, 6, 0b010, 5, 0));

        AssertTrap(Code, 0x402);
        Assert.That(Csrs.TriggerTdata1[0] & CSRFile.MCONTROL_HIT, Is.Not.EqualTo(0ul), "trigger 0 hit");
        Assert.That(Csrs.TriggerTdata1[1] & CSRFile.MCONTROL_HIT, Is.EqualTo(0ul), "trigger 1 did not");
    }

    [Test]
    public void Triggers_CountKeptAcrossReset_SettingsCleared()
    {
        _cpu.Triggers = 2;
        Csrs.Write(CSRFile.TSELECT, 1);
        Arm(CSRFile.MCONTROL_M | CSRFile.MCONTROL_LOAD, 0x400);
        _cpu.Reset();

        Assert.That(Csrs.Read(CSRFile.TSELECT), Is.EqualTo(0u), "tselect resets to 0");
        Assert.That(Csrs.TriggerArm, Is.EqualTo((byte)0), "nothing armed");
        Csrs.Write(CSRFile.TSELECT, 1);
        Assert.That(Csrs.Read(CSRFile.TSELECT), Is.EqualTo(1u), "trigger 1 still exists");
        Assert.That(Csrs.Read(CSRFile.TDATA2), Is.EqualTo(0u));
    }

    [TestCase(0)]
    [TestCase(CSRFile.MAX_TRIGGERS + 1)]
    public void Triggers_OutOfRange_Throws(int triggers)
    {
        Assert.Throws<System.ArgumentOutOfRangeException>(() => _cpu.Triggers = triggers);
    }

    // ── RetroCore debugger breakpoint ────────────────────────────────

    [Test]
    public void DebuggerBreakpoint_PausesBeforeTheInstruction_ExecuteManyStops()
    {
        for (uint a = 0; a < 0x20; a += 4) _bus.WriteMemory32(a, EncI(OP_IMM, 5, 0, 5, 1));   // ADDI x5, x5, 1
        _cpu.Debugger = new BreakAt(0x8);
        _cpu.Registers.State.PC = 0;

        _cpu.ExecuteMany(100);

        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(0x8ul));
        Assert.That(GetX(5), Is.EqualTo(2u), "two instructions ran, the one at 0x8 did not");
        Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
        Assert.That(Csrs.Read(CSRFile.MCAUSE), Is.EqualTo(0u), "the guest sees nothing");
    }

    [Test]
    public void DebuggerBreakpoint_Continue_RunsPastIt_AndStopsThereOnTheNextVisit()
    {
        // A loop of 4 instructions at 0x0-0xC: three ADDIs, then JAL x0, -12 back to 0x0.
        _bus.WriteMemory32(0x0, EncI(OP_IMM, 5, 0, 5, 1));    // ADDI x5, x5, 1
        _bus.WriteMemory32(0x4, EncI(OP_IMM, 6, 0, 6, 1));    // ADDI x6, x6, 1  <- breakpoint
        _bus.WriteMemory32(0x8, EncI(OP_IMM, 7, 0, 7, 1));    // ADDI x7, x7, 1
        _bus.WriteMemory32(0xC, 0xFF5FF06Fu);                  // JAL x0, -12
        _cpu.Debugger = new BreakAt(0x4);
        _cpu.Registers.State.PC = 0;

        _cpu.ExecuteMany(100);
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(0x4ul), "first stop");
        Assert.That(GetX(6), Is.EqualTo(0u));

        // Continue: the instruction under the breakpoint runs, and the loop comes round to
        // the breakpoint again.
        _cpu.ClearStopMode();
        _cpu.ExecuteMany(100);
        Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(0x4ul), "second stop, one loop later");
        Assert.That(GetX(5), Is.EqualTo(2u), "the ADDI at 0x0 ran twice");
        Assert.That(GetX(6), Is.EqualTo(1u), "the ADDI under the breakpoint ran once");
        Assert.That(GetX(7), Is.EqualTo(1u));
    }

    [Test]
    public void DebuggerBreakpoint_StepFromIt_RunsOneInstruction()
    {
        for (uint a = 0; a < 0x20; a += 4) _bus.WriteMemory32(a, EncI(OP_IMM, 5, 0, 5, 1));   // ADDI x5, x5, 1
        _cpu.Debugger = new BreakAt(0x8);
        _cpu.Registers.State.PC = 0;
        _cpu.ExecuteMany(100);
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(0x8ul));

        // A step is a resume of one instruction, as the DAP session does it.
        _cpu.ClearStopMode();
        _cpu.ExecuteOne();

        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(0xCul), "moved off the breakpoint");
        Assert.That(GetX(5), Is.EqualTo(3u));
    }

    [Test]
    public void DebuggerBreakpoint_PcChangedWhileStopped_TheNewPcIsCheckedNormally()
    {
        for (uint a = 0; a < 0x20; a += 4) _bus.WriteMemory32(a, EncI(OP_IMM, 5, 0, 5, 1));   // ADDI x5, x5, 1
        _cpu.Debugger = new BreakAt(0x8);
        _cpu.Registers.State.PC = 0;
        _cpu.ExecuteMany(100);
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(0x8ul));

        // Moved back to 0x0 while stopped: the run reaches 0x8 again and stops there.
        _cpu.Registers.State.PC = 0;
        _cpu.ClearStopMode();
        _cpu.ExecuteMany(100);

        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(0x8ul));
        Assert.That(GetX(5), Is.EqualTo(4u), "0x0 and 0x4 ran twice, 0x8 not at all");
    }

    // ── Helpers ──────────────────────────────────────────────────────

    private void Arm(uint fields, uint tdata2)
    {
        Csrs.Write(CSRFile.TDATA1, 0);
        Csrs.Write(CSRFile.TDATA2, tdata2);
        Csrs.Write(CSRFile.TDATA1, Mcontrol | fields);
    }

    // PMP entry 0: NAPOT over the whole address space, RWX (pmpaddr all ones, Table 14).
    private void GrantAllToU()
    {
        Csrs.Write(CSRFile.PMPADDR0, 0xFFFFFFFF);
        Csrs.Write(CSRFile.PMPCFG0, (uint)(CSRFile.PMP_A_NAPOT | CSRFile.PMP_R | CSRFile.PMP_W | CSRFile.PMP_X));
    }

    // PMP entry 0: NAPOT over 0x0-0xFF, execute only.
    private void GrantCodeOnlyToU()
    {
        Csrs.Write(CSRFile.PMPADDR0, 0x1F);
        Csrs.Write(CSRFile.PMPCFG0, (uint)(CSRFile.PMP_A_NAPOT | CSRFile.PMP_X));
    }

    private void Run(uint addr, params uint[] words)
    {
        for (int i = 0; i < words.Length; i++) _bus.WriteMemory32(addr + (uint)(i * 4), words[i]);
        _cpu.Registers.State.PC = addr;
        for (int i = 0; i < words.Length; i++) _cpu.ExecuteOne();
    }

    private void AssertTrap(uint mepc, uint mtval)
    {
        Assert.That(Csrs.Read(CSRFile.MCAUSE), Is.EqualTo((uint)ExceptionCause.Breakpoint), "mcause");
        Assert.That(Csrs.Read(CSRFile.MEPC), Is.EqualTo(mepc), "mepc");
        Assert.That(Csrs.Read(CSRFile.MTVAL), Is.EqualTo(mtval), "mtval");
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)MtvecBase), "pc = mtvec");
        Assert.That(_cpu.Registers.State.PrivMode, Is.EqualTo(CpuStateRiscV.PRIV_M));
    }

    // Stands in for the DAP session: a breakpoint table with one address.
    private sealed class BreakAt : IDebuggerHost
    {
        private readonly uint _pc;

        public BreakAt(uint pc)
        {
            _pc = pc;
        }

        public bool ShouldBreak(uint pc) => pc == _pc;

        public void OnInstructionExecuted(uint pc, InstructionFlags flags)
        {
        }
    }
}
