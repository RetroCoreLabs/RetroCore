//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Dap.Server.Hosting;
using RetroCore.Debugger.Symbols;
using RetroCore.Debugger.Symbols.Internal;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// Steps, holds and goodbyes on a machine with two processors that take turns: the 6502 and the Z80 of the SoftCard,
    /// over one connection.
    /// </summary>
    /// <remarks>
    /// The 6502 at 300 gives the bus to the Z80, and when it has it back calls its subroutine at 106 (INC $2001), gives
    /// the bus away again and jumps to itself. The Z80 at 100 sets its stack, calls 110 at 103, and jumps to itself at 107.
    /// Its subroutine adds one to 1000 ($2000 of the Apple) and gives the bus to the 6502 before it returns. Its call comes
    /// back to 106, an address the 6502 runs through in between.
    /// </remarks>
    [TestFixture]
    public sealed class SoftCardStepTests
    {
        private const int Thread6502 = 1;
        private const int ThreadZ80 = 2;
        private const uint Call = 0x0103;
        private const uint AfterCall = 0x0106;
        private const uint EndZ80 = 0x0107;
        private const uint Subroutine = 0x0110;
        private const uint InSubroutine = 0x0113;
        private const uint GivesBusAway = 0x0114;

        // Runs the machine as a program does: slice after slice, while nobody holds it.
        private sealed class Host : IDapMachineHost
        {
            public bool IsRunning { get; private set; } = true;

            public void SetRunning(bool run) => IsRunning = run;

            public void RunBetweenSlices(DapMachineWork work) => work();
        }

        private sealed class LineTable : FrozenTableSymbolProviderBase
        {
            public LineTable(FrozenSymbolTable table)
                : base(table, Array.Empty<SymbolModule>(), new[] { new SourceFileEntry("z80.asm", "z80.asm", 0, "test") })
            {
            }

            public override string Name => "test";
        }

        private readonly List<StoppedEventBody> _stops = new List<StoppedEventBody>();
        private AppleIIPlusMachine _machine = null!;
        private SoftCard _card = null!;
        private Host _host = null!;
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new AppleIIPlusMachine();
            _card = new SoftCard();
            _machine.InstallCard(4, _card);
            _machine.Cpu.TurboMode = true;
            Put(_machine.Cpu, 0x0300, 0x8D, 0x00, 0xC4, 0x20, 0x06, 0x01, 0x8D, 0x00, 0xC4, 0x4C, 0x09, 0x03);
            Put(_machine.Cpu, 0x0106, 0xEE, 0x01, 0x20, 0x60);
            Put(_card.Z80, 0x0100, 0x31, 0x00, 0x20, 0xCD, 0x10, 0x01, 0x00, 0x18, 0xFE);
            Put(_card.Z80, 0x0110, 0x21, 0x00, 0x10, 0x34, 0x32, 0x00, 0xE4, 0xC9);
            Assert.That(_machine.Cpu.TryGotoAddress(0x0300, out string? error), Is.True, error);
            Assert.That(_card.Z80.TryGotoAddress(0x0100, out error), Is.True, error);

            _host = new Host();
            _session = new DapDebugSession { MachineHost = _host };
        }

        [TearDown]
        public void TearDown()
        {
            _client.Dispose();
            _transport.Dispose();
            _session.Dispose();
            _machine.Dispose();
        }

        private static void Put(CpuBase cpu, uint at, params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++) cpu.WriteByteForDebugger(at + (uint)i, bytes[i]);
        }

        private void Connect()
        {
            _session.Attach(_machine);
            _transport = new InProcessTransport(_session);
            _client = new DapClient(_transport);
            _stops.Clear();
            _client.Stopped += _stops.Add;
            _transport.Open();
        }

        private void RunWhileLetRun()
        {
            for (int i = 0; i < 20 && _host.IsRunning; i++) _machine.Run(20);
        }

        private void SetBreakpoints(params string[] references)
        {
            InstructionBreakpoint[] wanted = new InstructionBreakpoint[references.Length];
            for (int i = 0; i < wanted.Length; i++) wanted[i] = new InstructionBreakpoint { InstructionReference = references[i] };
            List<Breakpoint> set = _client.SetInstructionBreakpoints(wanted).Breakpoints;
            for (int i = 0; i < set.Count; i++) Assert.That(set[i].Verified, Is.True, set[i].Message);
        }

        // Runs to a place in the Z80's program, and takes the break point away again.
        private void StandInZ80At(uint address)
        {
            Connect();
            SetBreakpoints("z80/0x" + address.ToString("X"));
            RunWhileLetRun();
            AssertStop(ThreadZ80, DapStopReason.Breakpoint, address);
            SetBreakpoints();
            _stops.Clear();
        }

        // There was one stop, and the whole machine stands.
        private void AssertStop(int thread, DapStopReason reason, uint address)
        {
            Assert.That(_stops, Has.Count.EqualTo(1));
            Assert.That(_stops[0].ThreadId, Is.EqualTo(thread));
            Assert.That(_stops[0].Reason, Is.EqualTo(reason));
            CpuBase cpu = thread == ThreadZ80 ? _card.Z80 : _machine.Cpu;
            Assert.That(cpu.CpuRegisters!.PC, Is.EqualTo(address));
            Assert.That(_host.IsRunning, Is.False);
        }

        private void AssertRunsToTheEnd()
        {
            _stops.Clear();
            Assert.That(_host.IsRunning, Is.True);
            RunWhileLetRun();
            Assert.That(_stops, Is.Empty);
            Assert.That(_card.Z80.CpuRegisters!.PC, Is.EqualTo(EndZ80));
            Assert.That(_card.IsOn, Is.True);
        }

        /// <summary>
        /// Step over and step out of the Z80 end behind its call. The 6502 has the bus for a while in between and runs
        /// through the same address, which is no stop.
        /// </summary>
        /// <param name="over">
        /// True for step over, false for step out.
        /// </param>
        [TestCase(true)]
        [TestCase(false)]
        public void AStepOfTheZ80_GoesThroughTheOtherProcessor(bool over)
        {
            StandInZ80At(over ? Call : InSubroutine);

            if (over) _client.Next(ThreadZ80, SteppingGranularity.Instruction);
            else _client.StepOut(ThreadZ80);
            Assert.That(_host.IsRunning, Is.True, "the subroutine must run");
            RunWhileLetRun();

            AssertStop(ThreadZ80, DapStopReason.Step, AfterCall);
            Assert.That(_machine.Bus.ReadMemory(0x2000), Is.EqualTo(1), "the Z80's subroutine");
            Assert.That(_machine.Bus.ReadMemory(0x2001), Is.EqualTo(1), "the 6502's subroutine");
            Assert.That(_machine.Cpu.StopMode, Is.EqualTo(StopMode.PAUSED), "the 6502 is held");

            _client.Continue(Thread6502);
            AssertRunsToTheEnd();
        }

        /// <summary>
        /// Step out without a call is refused with the reason, and nothing moves.
        /// </summary>
        [Test]
        public void StepOut_OfNoCall_IsRefused()
        {
            StandInZ80At(Call);
            DapResponse answer = _client.SendRequest(DapCommands.StepOut, new StepOutRequest { ThreadId = ThreadZ80 });
            Assert.That(answer.Success, Is.False);
            Assert.That(answer.Message, Does.Contain("no subroutine"));
            Assert.That(_stops, Is.Empty);
            Assert.That(_host.IsRunning, Is.False);
            Assert.That(_card.Z80.CpuRegisters!.PC, Is.EqualTo(Call));
        }

        /// <summary>
        /// A step by source line uses the symbols of the processor that steps. Step over goes to the next line, step in to
        /// the first line of the subroutine.
        /// </summary>
        /// <param name="over">
        /// True for step over, false for step in.
        /// </param>
        [TestCase(true)]
        [TestCase(false)]
        public void AStepByLine_UsesTheLinesOfItsProcessor(bool over)
        {
            SymbolTableBuilder lines = new SymbolTableBuilder();
            lines.AddSourceLine("z80.asm", 10, 0x0100);
            lines.AddSourceLine("z80.asm", 11, AfterCall);
            lines.AddSourceLine("z80.asm", 20, Subroutine);
            _card.Z80.SymbolProvider = new LineTable(lines.Freeze());
            StandInZ80At(Call);

            if (over) _client.Next(ThreadZ80);
            else _client.StepIn(ThreadZ80);
            RunWhileLetRun();

            AssertStop(ThreadZ80, DapStopReason.Step, over ? AfterCall : Subroutine);
            Assert.That(_machine.Bus.ReadMemory(0x2001), Is.EqualTo(over ? 1 : 0));
        }

        /// <summary>
        /// A break point of the 6502 ends the step of the Z80: later the Z80 does not stop where the step was going.
        /// </summary>
        [Test]
        public void AStopOfTheOtherProcessor_EndsTheStep()
        {
            StandInZ80At(Call);
            SetBreakpoints("0x0106");

            _client.Next(ThreadZ80, SteppingGranularity.Instruction);
            RunWhileLetRun();
            AssertStop(Thread6502, DapStopReason.Breakpoint, 0x0106);

            _client.Continue(Thread6502);
            AssertRunsToTheEnd();
        }

        /// <summary>
        /// A break point bound to a physical address where a step ends is told as the break point.
        /// </summary>
        [Test]
        public void ABoundBreakpointAtTheEndOfAStep_IsToldAsABreakpoint()
        {
            StandInZ80At(Call);
            SetBreakpoints("z80/phys:0x1106");
            _client.Next(ThreadZ80, SteppingGranularity.Instruction);
            RunWhileLetRun();
            AssertStop(ThreadZ80, DapStopReason.Breakpoint, AfterCall);
            Assert.That(_stops[0].HitBreakpointIds, Has.Count.EqualTo(1));
            _client.Continue(ThreadZ80);
            AssertRunsToTheEnd();
        }

        /// <summary>
        /// Single steps take the 6502's turn with them. One that ends on a break point has not met it: going on, also with the
        /// other thread's number, does not stop there.
        /// </summary>
        /// <param name="thread">
        /// The thread in the request to go on.
        /// </param>
        [TestCase(Thread6502)]
        [TestCase(ThreadZ80)]
        public void GoingOn_AfterAStepOntoABreakpoint_PassesIt(int thread)
        {
            StandInZ80At(GivesBusAway);
            SetBreakpoints("z80/0x0106");
            _client.StepIn(ThreadZ80, null, SteppingGranularity.Instruction);
            AssertStop(ThreadZ80, DapStopReason.Step, 0x0117);
            Assert.That(_card.IsOn, Is.False);
            _stops.Clear();
            _client.StepIn(ThreadZ80, null, SteppingGranularity.Instruction);
            AssertStop(ThreadZ80, DapStopReason.Step, AfterCall);
            Assert.That(_machine.Bus.ReadMemory(0x2001), Is.EqualTo(1), "the 6502 had its turn");

            _client.Continue(thread);
            AssertRunsToTheEnd();
        }

        /// <summary>
        /// A client that joins and asks for a stop holds both processors and hears of one stop.
        /// </summary>
        [Test]
        public void AStopAtAttach_HoldsBothProcessors()
        {
            Connect();
            _client.Attach(stop: true);
            Assert.That(_stops, Has.Count.EqualTo(1));
            Assert.That(_stops[0].ThreadId, Is.EqualTo(Thread6502));
            Assert.That(_host.IsRunning, Is.False);
            Assert.That(_machine.Cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(_card.Z80.StopMode, Is.EqualTo(StopMode.PAUSED));

            _client.Continue(ThreadZ80);
            Assert.That(_machine.Cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(_card.Z80.StopMode, Is.EqualTo(StopMode.NONE));
            AssertRunsToTheEnd();
        }

        /// <summary>
        /// A machine that waits for its first client: a break point on the Z80 can be set before anything runs, and is met.
        /// </summary>
        [Test]
        public void AMachineThatWaitsForItsClient_StandsUntilContinue()
        {
            _session.WaitForClient = true;
            Connect();
            Assert.That(_host.IsRunning, Is.False);
            _client.Attach();
            Assert.That(_stops, Has.Count.EqualTo(1));
            Assert.That(_stops[0].Reason, Is.EqualTo(DapStopReason.Entry));
            SetBreakpoints("z80/0x0103");
            Assert.That(_stops, Has.Count.EqualTo(1), "the Z80 is not stopped a second time");
            Assert.That(_machine.Cpu.CpuRegisters!.PC, Is.EqualTo(0x0300));

            _stops.Clear();
            _client.Continue();
            RunWhileLetRun();
            AssertStop(ThreadZ80, DapStopReason.Breakpoint, Call);
        }

        /// <summary>
        /// The client goes while the Z80 stands at a break point: the whole machine runs on.
        /// </summary>
        [Test]
        public void Disconnect_WhileTheZ80Stands_LetsTheMachineRun()
        {
            StandInZ80At(Call);
            _client.Disconnect();
            Assert.That(_machine.Cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(_card.Z80.StopMode, Is.EqualTo(StopMode.NONE));
            AssertRunsToTheEnd();
        }

        /// <summary>
        /// The client goes and wants the machine left standing: it stands, with both processors.
        /// </summary>
        [Test]
        public void Disconnect_WithTheWishToStand_LeavesBothStanding()
        {
            StandInZ80At(Call);
            _client.Disconnect(suspendDebuggee: true);
            Assert.That(_host.IsRunning, Is.False);
            Assert.That(_machine.Cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(_card.Z80.StopMode, Is.EqualTo(StopMode.PAUSED));
        }

        /// <summary>
        /// A Z80 debugged over a port of its own has the same host: its stop holds the machine.
        /// </summary>
        [Test]
        public void AProcessorWithItsOwnPort_HoldsTheMachineToo()
        {
            Connect();
            using MultiCpuDapCoordinator coordinator = new MultiCpuDapCoordinator();
            coordinator.EnableCpu(_machine, "z80", 0);
            _card.Z80.EnterStopMode(StopMode.PAUSED, "user pause");
            Assert.That(_host.IsRunning, Is.False);
            Assert.That(_stops, Is.Empty, "told on its own port");
        }
    }
}
