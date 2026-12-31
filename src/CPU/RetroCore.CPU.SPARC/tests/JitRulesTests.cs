// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Cpu;
using RetroCore.CPU.Base;
using RetroCore.Testing;
using static RetroCore.CPU.SPARC.Tests.JitSideBySideTests;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// The rules of generated code one by one: when it may run, when it must not, and that it ends where
/// it is told to.
/// </summary>
[TestFixture]
public class JitRulesTests
{
    private const uint Code = 0x1000;

    // A loop over two blocks: add 1 to %l0, 8 times NOP, back with the last word's branch.
    private static JitTestCpu Loop()
    {
        JitTestCpu test = new JitTestCpu(generated: true);
        for (int i = 0; i < 16; i++) test.Words[(Code / 4) + i] = Nop;
        test.Words[Code / 4] = Format3Immediate(2, 0x00, 16, 16, 1);
        test.Words[(Code / 4) + 14] = Branch(8, false, -14);
        test.Start(Code, CpuState.PSR_S | CpuState.PSR_ET, 0x10000);
        test.Run(64);
        Assert.That(test.Cpu.RunAhead(16), Is.EqualTo(16), "the loop runs as generated code");
        return test;
    }

    [Test]
    public void ItRunsExactlyAsManyInstructionsAsItIsAllowed()
    {
        using JitTestCpu test = Loop();
        for (int most = 1; most < 100; most++)
        {
            long before = test.Cpu.TotalCycles;
            int ran = test.Cpu.RunAhead(most);
            Assert.That(ran, Is.InRange(0, most));
            Assert.That(test.Cpu.TotalCycles - before, Is.EqualTo(ran), "clocks");
            test.Run(most - ran);
            Assert.That(test.Cpu.TotalCycles - before, Is.EqualTo(most), "clocks");
        }
    }

    [Test]
    public void WhateverTheDebuggerNeeds_IsObeyedFromTheNextInstruction()
    {
        using JitTestCpu test = Loop();
        SPARCCpu cpu = test.Cpu;
        cpu.CallStack = null;
        DebuggerNeedsCheck.ObeyedFromTheNextInstruction(cpu, () =>
        {
            int ran = cpu.RunAhead(1);
            return ran != 0 ? ran : cpu.ExecuteOne();
        });
        cpu.Debugger = null;
        Assert.That(cpu.RunAhead(16), Is.Not.Zero, "nobody looks any more");
        Assert.That(cpu.RunsAs.Jit, Is.EqualTo(CpuJitState.On));
    }

    // A client that only looks on, and one that also has a breakpoint.
    [Test]
    public void AClient_LeavesGeneratedCodeOn_AndABreakpointDoesNot()
    {
        using JitTestCpu test = Loop();
        SPARCCpu cpu = test.Cpu;
        Assert.That(cpu.Jit!.NotesInstructions, Is.False);
        test.Client(true);
        test.Run(200);
        Assert.That(cpu.RunsAs.Jit, Is.EqualTo(CpuJitState.On));
        Assert.That(cpu.Jit!.NotesInstructions, Is.True);
        Assert.That(cpu.RunAhead(16), Is.EqualTo(16), "the loop runs as generated code");

        test.StopAt = Code + 0x20;
        cpu.DebuggerNeedsChanged();
        Assert.That(cpu.RunsAs.Jit, Is.EqualTo(CpuJitState.Waiting));
        Assert.That(cpu.RunAhead(16), Is.Zero);
        for (int i = 0; i < 17 && cpu.StopMode == StopMode.NONE; i++) cpu.ExecuteOne();
        Assert.That(cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
        Assert.That(cpu.State.PC, Is.EqualTo(Code + 0x20));

        test.StopAt = null;
        test.Client(false);
        cpu.ClearStopMode();
        test.Run(200);
        Assert.That(cpu.RunAhead(16), Is.EqualTo(16));
        Assert.That(cpu.RunsAs.Jit, Is.EqualTo(CpuJitState.On));
        Assert.That(cpu.Jit!.NotesInstructions, Is.False, "nothing is paid without a client");
        uint[] before = test.Recent();
        test.Run(200);
        Assert.That(test.Recent(), Is.EqualTo(before), "nobody wants the list any more");
    }

    // BA,a to itself: a program that has given up. What ran before it must not go out of the list.
    [Test]
    public void AJumpToItself_StandsInTheListOnce()
    {
        using JitTestCpu plain = new JitTestCpu(generated: false);
        using JitTestCpu generated = new JitTestCpu(generated: true);
        JitTestCpu[] both = { plain, generated };
        for (int t = 0; t < both.Length; t++)
        {
            for (int i = 0; i < 400; i++) both[t].Words[(Code / 4) + i] = Nop;
            both[t].Words[(Code / 4) + 400] = Branch(8, true, 0);
            both[t].Start(Code, CpuState.PSR_S | CpuState.PSR_ET, 0x10000);
            both[t].Client(true);
            both[t].Run(100_000);
        }
        Assert.That(generated.Cpu.JitInstructions, Is.GreaterThan(90_000), "it ran as generated code");
        uint[] list = generated.Recent();
        Assert.That(list, Has.Length.EqualTo(CpuBase.PcHistoryCapacity));
        Assert.That(list[^1], Is.EqualTo(Code + 1600));
        Assert.That(list[^2], Is.EqualTo(Code + 1596));
        Assert.That(list, Is.EqualTo(plain.Recent()));
    }

    [Test]
    public void AnInterrupt_IsTakenBeforeTheNextInstruction()
    {
        using JitTestCpu test = Loop();
        test.Cpu.RaiseInterrupt(9);
        Assert.That(test.Cpu.RunAhead(100), Is.Zero);
        test.Run(1);
        Assert.That(test.Cpu.State.PC, Is.EqualTo(0x10190u), "trap type 0x19, interrupt level 9");
    }

    [Test]
    public void AnInterruptThatIsHeldBack_DoesNotStopIt()
    {
        using JitTestCpu test = Loop();
        test.Cpu.State.PSR |= 0xF00;
        test.Cpu.RaiseInterrupt(9);
        Assert.That(test.Cpu.RunAhead(100), Is.Not.Zero);
    }

    [TestCase(nameof(CpuState.Annulled))]
    [TestCase(nameof(CpuState.HaltedFlag))]
    [TestCase("a branch is under way")]
    [TestCase("another data window")]
    [TestCase("a closed fetch window")]
    [TestCase("another mode")]
    public void ItDoesNotRun_With(string what)
    {
        using JitTestCpu test = Loop();
        ref CpuState state = ref test.Cpu.State;
        switch (what)
        {
            case nameof(CpuState.Annulled): state.Annulled = 1; break;
            case nameof(CpuState.HaltedFlag): state.HaltedFlag = 1; break;
            case "a branch is under way": state.NPC = Code; break;
            case "another data window": state.DataWindow = null; break;
            case "a closed fetch window": test.Fetch.Close(); break;
            default: state.PSR ^= CpuState.PSR_S; break;
        }
        Assert.That(test.Cpu.RunAhead(100), Is.Zero);
    }

    [Test]
    public void ABlockWithOtherWords_IsTranslatedAgain()
    {
        using JitTestCpu test = Loop();
        test.Words[Code / 4] = Format3Immediate(2, 0x00, 17, 17, 5);
        test.Fetch.Close();
        uint before = test.Cpu.ReadIntegerRegister(17);
        long blocks = test.Cpu.JitBlocksMade;
        test.Run(160);
        Assert.That(test.Cpu.ReadIntegerRegister(17), Is.GreaterThan(before + 20));
        Assert.That(test.Cpu.JitBlocksMade, Is.EqualTo(blocks + 1));

        // The old words again: their code is still known.
        test.Words[Code / 4] = Format3Immediate(2, 0x00, 16, 16, 1);
        test.Fetch.Close();
        test.Run(160);
        Assert.That(test.Cpu.JitBlocksMade, Is.EqualTo(blocks + 1));
    }

    [TestCase(0u)]
    [TestCase(CpuState.PSR_S)]
    public void AJumpToARegister_StaysInGeneratedCode_InBothModes(uint mode)
    {
        using JitTestCpu test = new JitTestCpu(generated: true);
        for (int i = 0; i < 16; i++) test.Words[(Code / 4) + i] = Nop;
        test.Words[(Code / 4) + 14] = Format3Immediate(2, 0x38, 0, 1, 0);          // jmpl %g1,%g0
        test.Start(Code, mode | CpuState.PSR_ET, 0x10000);
        RegisterAccess.WriteReg(ref test.Cpu.State, 1, Code);
        test.Run(64);
        Assert.That(test.Cpu.RunAhead(100), Is.GreaterThan(80), "six times round in one call");
    }

    // A block the window has lost does not end the call: one of the CPU's own instructions at each of them would
    // cost more than the block.
    [Test]
    public void ABlockTheWindowLost_IsOpenedAgain_InTheSameCall()
    {
        using JitTestCpu test = Loop();
        test.Opens = true;
        test.Fetch.Close();
        long accesses = test.PathAccesses;
        uint count = test.Cpu.ReadIntegerRegister(16);
        Assert.That(test.Cpu.RunAhead(160), Is.EqualTo(160), "all in one call");
        Assert.That(test.PathAccesses, Is.EqualTo(accesses + 2), "each of the two blocks was opened once");
        Assert.That(test.Cpu.ReadIntegerRegister(16), Is.EqualTo(count + 10));
    }

    // The tracker of calls hears of a call between two blocks. A register watch it sets
    // there, or a data window it takes away, counts from the next instruction on.
    [Test]
    public void WhatTheCallTrackerAsksFor_IsObeyedAtTheNextBlock([Values] bool watchesARegister)
    {
        const uint Called = 0x2020;
        using JitTestCpu test = Loop();
        test.Opens = true;
        test.Words[(Code / 4) + 1] = (1u << 30) | ((Called - Code - 4) / 4);
        for (int i = 0; i < 8; i++) test.Words[(Called / 4) + i] = Nop;
        test.Words[(Called / 4) + 6] = Branch(8, false, -6);
        test.Start(Code, CpuState.PSR_S | CpuState.PSR_ET, 0x10000);
        test.Fetch.Close();
        // The last places can stay empty: a branch runs only together with its delay slot.
        Assert.That(test.Cpu.RunAhead(100), Is.GreaterThan(90), "the call and what follows run as generated code");

        test.Start(Code, CpuState.PSR_S | CpuState.PSR_ET, 0x10000);
        test.Fetch.Close();
        test.AtACall = () =>
        {
            if (watchesARegister) test.Cpu.ArmRegisterWatch(new RegisterWatch { RegisterName = "PC", Mode = RegisterWatchMode.AnyChange, Read = registers => registers.PC });
            else test.Cpu.State.DataWindow = null;
        };
        Assert.That(test.Cpu.RunAhead(100), Is.EqualTo(3), "up to the delay slot of the call");
        Assert.That(test.Cpu.State.PC, Is.EqualTo(Called));
    }

    // A flag or a watch from another thread is looked at between two calls, so a call has a longest length.
    [Test]
    public void OneCall_NeverRunsMoreThanTheLongestStretch()
    {
        using JitTestCpu test = Loop();
        test.Opens = true;
        test.Fetch.Close();
        Assert.That(test.Cpu.RunAhead(1_000_000), Is.EqualTo(SparcJitContext.MostInstructions));
    }

    [Test]
    public void TheMarksOfTheLastTrap_AreGoneBehindTheFirstInstruction()
    {
        using JitTestCpu test = Loop();
        test.Cpu.State.TrapEntered = 1;
        test.Cpu.State.AccessTrapTaken = 1;
        Assert.That(test.Cpu.RunAhead(16), Is.Not.Zero);
        Assert.That(test.Cpu.State.TrapEntered, Is.Zero);
        Assert.That(test.Cpu.State.AccessTrapTaken, Is.Zero);
    }

    // The block at 0x81020 falls into the same set of the block table as the one at 0x1000 but into
    // another place of the window. With four versions of its words it pushes the first block out while
    // the window still holds that one.
    [Test]
    public void ABlockPushedOutOfTheTable_IsNotRunAnyMore()
    {
        using JitTestCpu test = Loop();
        const uint Other = JitTestCpu.SecondCode + 0x1020;
        long blocks = test.Cpu.JitBlocksMade;
        for (int i = 0; i < 4; i++)
        {
            for (int w = 0; w < 8; w++) test.Words[(0x3020 / 4) + w] = Nop;
            test.Words[0x3020 / 4] = Format3Immediate(2, 0x00, 17, 17, 100 + i);
            test.Words[(0x3020 / 4) + 6] = Branch(8, false, -6);
            test.Fetch.Close(1);
            test.Cpu.State.PC = Other;
            test.Cpu.State.NPC = Other + 4;
            test.Run(40);
        }
        Assert.That(test.Cpu.JitBlocksMade, Is.EqualTo(blocks + 4));
        uint count = test.Cpu.ReadIntegerRegister(16);
        uint others = test.Cpu.ReadIntegerRegister(17);
        test.Cpu.State.PC = Code;
        test.Cpu.State.NPC = Code + 4;
        Assert.That(test.Fetch.Keys[0], Is.EqualTo(InstructionWindow.Key(Code, 1)), "the window still holds the first block");
        test.Run(16);
        Assert.That(test.Cpu.ReadIntegerRegister(16), Is.EqualTo(count + 1));
        Assert.That(test.Cpu.ReadIntegerRegister(17), Is.EqualTo(others));
        Assert.That(test.Cpu.State.PC, Is.EqualTo(Code));
    }

    [Test]
    public void SwitchedOff_NothingIsGenerated()
    {
        using JitTestCpu test = Loop();
        test.Cpu.Use(new CpuOptions { Jit = CpuJit.Off });
        Assert.That(test.Cpu.RunAhead(100), Is.Zero);
        test.Run(100);
        test.Cpu.Use(new CpuOptions { Jit = CpuJit.On });
        Assert.That(test.Cpu.RunsAs.Jit, Is.EqualTo(CpuJitState.On));
        Assert.That(test.Cpu.JitBlocksMade, Is.Zero, "a fresh start");
        test.Cpu.Jit!.Meetings = 1;
        test.Run(100);
        Assert.That(test.Cpu.JitInstructions, Is.Not.Zero);
    }

    [Test]
    public void WithoutWindowsOnTheCaches_ItStaysOff_AndTheCpuRuns()
    {
        TestBus bus = new TestBus();
        SPARCCpu cpu = new SPARCCpu(bus, CpuLevel.CY7C601);
        cpu.Use(new CpuOptions { Jit = CpuJit.On });
        Assert.That(cpu.RunsAs.Jit, Is.EqualTo(CpuJitState.Off));
        Assert.That(cpu.RunAhead(100), Is.Zero);
        cpu.State.PC = 0x100;
        cpu.State.NPC = 0x104;
        bus.WriteInstruction(0x100, Nop);
        cpu.ExecuteOne();
        Assert.That(cpu.State.PC, Is.EqualTo(0x104u));
    }

    [Test]
    public void WhenTheCodeMemoryIsFull_ItStartsAgain()
    {
        using JitTestCpu test = Loop();
        long before = test.Cpu.ReadIntegerRegister(16);
        // Each round is another block of some hundred bytes, so the 64 MB fill long before a million.
        uint value = 0;
        while (test.Cpu.Jit!.Clears == 0)
        {
            test.Words[(Code / 4) + 1] = Format3Immediate(2, 0x00, 17, 0, (int)(value & 0xFFF));
            test.Words[(Code / 4) + 2] = Format3Immediate(2, 0x00, 18, 0, (int)(value >> 12));
            value++;
            test.Fetch.Close();
            test.Run(45);
            Assert.That(value, Is.LessThan(1_000_000u), "the code memory never fills");
        }
        test.Run(160);
        Assert.That(test.Cpu.ReadIntegerRegister(16), Is.GreaterThan(before));
        Assert.That(test.Cpu.RunAhead(16), Is.EqualTo(16));
    }
}
