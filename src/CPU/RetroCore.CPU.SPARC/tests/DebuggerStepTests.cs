// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Base;
using RetroCore.SystemBus;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Breakpoint, step in, step over and step out on a SPARC, driven over the debug protocol.
/// </summary>
/// <remarks>
/// A SPARC call has a delay slot, so a call at address A returns to A + 8 (SPARC Architecture
/// Manual Version 8, Table A-1: ret is jmpl %i7+8,%g0 and retl is jmpl %o7+8,%g0).
/// </remarks>
[TestFixture]
public class DebuggerStepTests
{
    private const uint Nop = 0x0100_0000u;
    private const uint Retl = 0x81C3_E008u;          // jmpl %o7+8,%g0
    private const uint Start = 0x1000;
    private const uint Subroutine = 0x2000;
    private const uint TrapTable = 0x3000;

    /// <summary>
    /// 1 MB of RAM and a SPARC whose instructions move the scheduler, as the Sun machines do it.
    /// </summary>
    private sealed class SparcMachine : MachineBase
    {
        private readonly SPARCCpu _cpu;

        public SparcMachine() : this(new MachineBuilder().WithCpuType(CpuArchitecture.SPARC)
            .Memory().Ram(0, 0xFFFFF, "RAM").Build())
        {
        }

        private SparcMachine(SystemBus.SystemBus bus) : base(bus, new SPARCCpu(bus, CpuLevel.CY7C601))
        {
            _cpu = (SPARCCpu)Cpu;
            EnableDeviceScheduler(40_000_000);
        }

        public SPARCCpu Processor => _cpu;

        public override long Run(int maxInstructions) => RunScheduled(new BoardStep(this), maxInstructions);

        public override void Reset() => _cpu.Reset();

        private readonly struct BoardStep : IScheduledCpuStep
        {
            private readonly SparcMachine _machine;
            public BoardStep(SparcMachine machine) => _machine = machine;
            public void Execute() => _machine.DeviceScheduler!.ProcessTicks(_machine._cpu.ExecuteOne());
        }
    }

    private SparcMachine _machine = null!;
    private DapDebugSession _session = null!;
    private DapClient _client = null!;

    private uint Pc => _machine.Processor.State.PC;

    [SetUp]
    public void SetUp()
    {
        _machine = new SparcMachine();
        for (uint a = 0; a < 0x4000; a += 4) _machine.Bus.WriteMemory32(a, Nop);
        // 1000: call 2000 ; 1004: inc %g2 (delay slot) ; 1008: inc %g3
        Write(Start, 0x4000_0400u, 0x8400_A001u, 0x8600_E001u);
        // 2000: inc %g1 ; 2004: retl ; 2008: inc %g1 (delay slot)
        Write(Subroutine, 0x8200_6001u, Retl, 0x8200_6001u);
        _machine.Reset();
        _machine.Processor.State.PC = Start;
        _machine.Processor.State.NPC = Start + 4;

        _session = new DapDebugSession();
        _session.Attach(_machine);
        _machine.Cpu.CallStack = new CallStackTracker();
        InProcessTransport transport = new InProcessTransport(_session);
        _client = new DapClient(transport);
        transport.Open();
    }

    [TearDown]
    public void TearDown()
    {
        _client?.Dispose();
        _session?.Dispose();
    }

    [Test]
    public void ABreakpoint_StopsInFrontOfTheInstruction_AndNoTimePasses()
    {
        SetBreakpoint(Subroutine + 4);

        long executed = _machine.Run(1000);

        Assert.That(Pc, Is.EqualTo(Subroutine + 4));
        Assert.That(executed, Is.EqualTo(3), "call, its delay slot and one instruction of the subroutine");
        Assert.That(_machine.RunState, Is.EqualTo(MachineRunState.Paused));
        Assert.That(_machine.DeviceScheduler!.CurrentTick, Is.EqualTo(3));
        Assert.That(_machine.Cpu.TotalCycles, Is.EqualTo(3));
    }

    [Test]
    public void AnAnnulledDelaySlot_DoesNotStop()
    {
        // ba,a 1010: the instruction at 1004 is never executed.
        Write(Start, 0x3080_0004u);
        SetBreakpoint(Start + 4);

        _machine.Run(10);

        Assert.That(_machine.Cpu.StopMode, Is.EqualTo(StopMode.NONE));
        Assert.That(_machine.Processor.State.PC, Is.GreaterThan(Start + 0x10));
    }

    [Test]
    public void StepIn_RunsOneInstruction()
    {
        Request(DapCommands.StepIn);
        Assert.That(Pc, Is.EqualTo(Start + 4), "the delay slot runs before the target");
        Request(DapCommands.StepIn);
        Assert.That(Pc, Is.EqualTo(Subroutine));
    }

    [Test]
    public void StepOver_RunsTheWholeSubroutine()
    {
        Request(DapCommands.Next);
        _machine.Run(1000);

        Assert.That(Pc, Is.EqualTo(Start + 8));
        Assert.That(_machine.Processor.Registers.G1, Is.EqualTo(2u));
        Assert.That(_machine.Processor.Registers.G2, Is.EqualTo(1u));
        Assert.That(_machine.Processor.Registers.G3, Is.EqualTo(0u));
    }

    [Test]
    public void StepOut_RunsToTheAddressTheSubroutineReturnsTo()
    {
        SetBreakpoint(Subroutine);
        _machine.Run(1000);
        Assert.That(Pc, Is.EqualTo(Subroutine));
        Assert.That(_machine.Cpu.CallStack!.Depth, Is.EqualTo(1));

        Request(DapCommands.StepOut);
        _machine.Run(1000);

        Assert.That(Pc, Is.EqualTo(Start + 8));
        Assert.That(_machine.Cpu.CallStack.Depth, Is.Zero);
    }

    [Test]
    public void StepOut_OfACallThatReturnsAStructure_RunsBehindTheUnimp()
    {
        // The UNIMP behind the delay slot, and the subroutine returns with jmp %o7+12 (Version 8
        // manual, section D.3, page 196). The outer call would return to that same address, so a
        // return told to the call list as it is would take both calls off it.
        Write(Start + 8, 0x0000_0010u);
        Write(Subroutine + 4, 0x81C3_E00Cu);
        _machine.Cpu.CallStack!.OnCall(0, 0, Start + 12);
        SetBreakpoint(Subroutine);
        _machine.Run(1000);
        Assert.That(_machine.Cpu.CallStack.Depth, Is.EqualTo(2));

        Request(DapCommands.StepOut);
        _machine.Run(1000);

        Assert.That(Pc, Is.EqualTo(Start + 12));
        Assert.That(_machine.Cpu.CallStack.Depth, Is.EqualTo(1));
    }

    [Test]
    public void StepOut_OfASystemCall_RunsToTheInstructionAfterIt()
    {
        // 1000: ta 3, trap type 83. The handler leaves the way a system call does: jmp %l2 ; rett %l2+4.
        Write(Start, 0x91D0_2003u);
        Write(TrapTable + 0x830, Nop, 0x81C4_A000u, 0x81CC_A004u);
        EnableTraps();
        SetBreakpoint(TrapTable + 0x830);
        _machine.Run(1000);
        Assert.That(Pc, Is.EqualTo(TrapTable + 0x830), "in the handler");
        Assert.That(_machine.Cpu.CallStack!.Depth, Is.EqualTo(1));

        Request(DapCommands.StepOut);
        _machine.Run(1000);

        Assert.That(Pc, Is.EqualTo(Start + 4));
        Assert.That(_machine.Cpu.CallStack.Depth, Is.Zero);
    }

    [Test]
    public void StepOut_OfAFaultHandler_RunsToTheInstructionThatFaulted()
    {
        // 1000: UNIMP, trap type 02. The handler has it run again: jmp %l1 ; rett %l2. Below it on
        // the tracker lies the call of a subroutine the handler makes and comes back from.
        Write(Start, 0x0000_0000u);
        Write(TrapTable + 0x020, 0xA810_000Fu, 0x7FFF_FBF7u, Nop, 0x9E10_0014u, 0x81C4_6000u, 0x81CC_A000u);
        EnableTraps();
        SetBreakpoint(TrapTable + 0x02C);
        _machine.Run(1000);
        Assert.That(Pc, Is.EqualTo(TrapTable + 0x02C), "in the handler, behind its call");
        Assert.That(_machine.Cpu.CallStack!.Depth, Is.EqualTo(1));

        Request(DapCommands.StepOut);
        _machine.Run(1000);

        Assert.That(Pc, Is.EqualTo(Start));
        Assert.That(_machine.Cpu.CallStack.Depth, Is.Zero);
    }

    [TestCase(0x4000_0400u, 0x1008u)]   // call 2000
    [TestCase(0x9FC0_6000u, 0x1008u)]   // jmpl %g1,%o7
    [TestCase(0x81C0_6000u, 0u)]        // jmp %g1: no return address
    [TestCase(0x81C3_E008u, 0u)]        // retl
    [TestCase(0x1080_0004u, 0u)]        // ba
    [TestCase(0x0100_0000u, 0u)]        // nop
    public void StepOverTarget_IsTheAddressAfterTheDelaySlot(uint instruction, uint expected)
    {
        Write(Start, instruction);
        Assert.That(_machine.Processor.TryGetStepOverTarget(out uint target), Is.EqualTo(expected != 0));
        Assert.That(target, Is.EqualTo(expected));
    }

    [Test]
    public void StepOverTarget_SkipsTheUnimpOfACallThatReturnsAStructure()
    {
        // Version 8 manual, section D.3 (page 196), "Functions Returning Aggregate Values": the caller puts an
        // UNIMP after the delay slot and the subroutine returns behind it.
        Write(Start + 8, 0x0000_0010u);
        Assert.That(_machine.Processor.TryGetStepOverTarget(out uint target), Is.True);
        Assert.That(target, Is.EqualTo(Start + 12));
    }

    // Supervisor mode, traps on, no window invalid, and the trap table at TrapTable.
    private void EnableTraps()
    {
        _machine.Processor.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
        _machine.Processor.State.WIM = 0;
        _machine.Processor.State.TBR = TrapTable;
    }

    private void Write(uint address, params uint[] words)
    {
        for (int i = 0; i < words.Length; i++) _machine.Bus.WriteMemory32(address + (uint)(4 * i), words[i]);
    }

    private void Request(string command)
    {
        DapResponse response = _client.SendRequest<object>(command, null);
        Assert.That(response.Success, Is.True, response.Message);
    }

    private void SetBreakpoint(uint address)
    {
        _client.SendRequest(DapCommands.SetInstructionBreakpoints, new SetInstructionBreakpointsRequest
        {
            Breakpoints = new List<InstructionBreakpoint>
            {
                new InstructionBreakpoint { InstructionReference = "0x" + address.ToString("X") },
            },
        });
        _machine.Cpu.ClearStopMode();
    }
}
