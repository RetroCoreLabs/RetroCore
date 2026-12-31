//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Concurrent;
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
using RetroCore.Debugger.Symbols;
using RetroCore.Debugger.Symbols.Internal;
using RetroCore.Hosting;
using RetroCore.Machines.Base;

namespace RetroCore.Hosting.Machines.Tests.Debugging
{
    /// <summary>
    /// A debugger on a network connection to a machine that an engine really runs, for each CPU: the
    /// machine runs on one thread while requests come in on another, as with an editor connected.
    /// </summary>
    [TestFixtureSource(typeof(CallProgram), nameof(CallProgram.All))]
    public class DebuggerOverTcpTests
    {
        // Far more than any stop here takes, also on a busy computer.
        private const int StopTimeoutMs = 20_000;

        private readonly CallProgram _program;
        private MachineBase _machine = null!;
        private EmulationEngine _engine = null!;
        private DapDebugSession _session = null!;
        private TcpTransport _transport = null!;
        private DapClient _client = null!;
        private BlockingCollection<StoppedEventBody> _stops = null!;

        /// <summary>Tests one CPU.</summary>
        /// <param name="program">The program on that CPU.</param>
        public DebuggerOverTcpTests(CallProgram program)
        {
            _program = program;
        }

        private uint Pc => _machine.Cpu.BreakpointAddress;

        /// <summary>Starts the machine and connects.</summary>
        [SetUp]
        public void SetUp()
        {
            _machine = _program.Make();
            _session = new DapDebugSession();
            _engine = new EmulationEngine(_session);
            _engine.AttachMachine(_machine);
            _engine.Debug.EnableTcp(0);
            _stops = new BlockingCollection<StoppedEventBody>();
            _transport = new TcpTransport("127.0.0.1", _session.TcpPort);
            _client = new DapClient(_transport);
            _client.Stopped += body => _stops.Add(body);
            _transport.Open();
            _engine.SetAutoRun(true);
            _engine.Start();
        }

        /// <summary>Stops everything.</summary>
        [TearDown]
        public void TearDown()
        {
            _client.Dispose();
            _transport.Dispose();
            _engine.Debug.DisableTcp();
            _engine.Dispose();
            _session.Dispose();
            _stops.Dispose();
        }

        // Which call of the subroutine the program is in, on a CPU with a stack; null on the others.
        private uint? StackPointer()
        {
            uint? stack = null;
            _engine.Invoke(() => stack = _machine.Cpu.TryGetStackPointer(out uint sp) ? sp : null);
            return stack;
        }

        private StoppedEventBody NextStop()
        {
            Assert.That(_stops.TryTake(out StoppedEventBody? stop, StopTimeoutMs), Is.True, "no stop was told");
            return stop!;
        }

        private void RunTo(uint address)
        {
            SetBreakpoint(address);
            _client.Continue();
            Assert.That(NextStop().Reason, Is.EqualTo(DapStopReason.Breakpoint));
            Assert.That(Pc, Is.EqualTo(address));
            _client.SetInstructionBreakpoints();
        }

        private void PauseAt(uint address)
        {
            _client.Pause();
            NextStop();
            RunTo(address);
        }

        private void SetBreakpoint(uint address)
            => _client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "0x" + address.ToString("X") });

        private DapResponse Step(string command)
            => _client.SendRequest(command, new NextRequest { ThreadId = 1, Granularity = SteppingGranularity.Instruction });

        // Each Invoke lets the engine's thread have a slice first if the machine runs.
        private void AssertTheMachineStands()
        {
            Assert.That(_engine.AutoRun, Is.False, "the engine holds the machine");
            long before = 0;
            _engine.Invoke(() => before = _machine.Cpu.TotalInstructionsExecuted);
            for (int i = 0; i < 20; i++) _client.Threads();
            long after = 0;
            _engine.Invoke(() => after = _machine.Cpu.TotalInstructionsExecuted);
            Assert.That(after, Is.EqualTo(before));
        }

        private void AssertStepEndedAt(uint address)
        {
            StoppedEventBody stop = NextStop();
            Assert.That(stop.Reason, Is.EqualTo(DapStopReason.Step));
            Assert.That(stop.HitBreakpointIds, Is.Null.Or.Empty, "the stop of a step is no break point of the client");
            Assert.That(Pc, Is.EqualTo(address));
            AssertTheMachineStands();
        }

        /// <summary>A break point stops the machine and it stays there.</summary>
        [Test]
        public void ABreakpoint_HoldsTheMachine()
        {
            PauseAt(_program.Call);

            AssertTheMachineStands();
            Assert.That(Pc, Is.EqualTo(_program.Call));
        }

        /// <summary>Step over a call, from a stop, runs the subroutine and stops behind the call.</summary>
        [Test]
        public void StepOver_ACall_StopsBehindIt()
        {
            PauseAt(_program.Call);

            Assert.That(Step(DapCommands.Next).Success, Is.True);

            AssertStepEndedAt(_program.AfterCall);
        }

        /// <summary>Step over the call of a subroutine to itself ends in the frame it began in.</summary>
        [Test]
        public void StepOver_ACallToItself_StopsInTheSameFrame()
        {
            // The first arrival after the loop's call: two more calls follow, and both come back to the
            // address behind this one.
            PauseAt(_program.Call);
            RunTo(_program.InnerCall);
            int frames = _client.StackTrace().StackFrames.Count;
            uint? stack = StackPointer();

            Assert.That(Step(DapCommands.Next).Success, Is.True);

            AssertStepEndedAt(_program.AfterInnerCall);
            Assert.That(_client.StackTrace().StackFrames, Has.Count.EqualTo(frames));
            Assert.That(StackPointer(), Is.EqualTo(stack), "in the frame it began in");
        }

        /// <summary>Step in goes to the first instruction of the subroutine, step out behind the call.</summary>
        [Test]
        public void StepIn_ThenStepOut()
        {
            PauseAt(_program.Call);
            Assert.That(Step(DapCommands.StepIn).Success, Is.True);
            NextStop();
            // A SPARC runs the instruction behind the call first.
            if (Pc != _program.Subroutine)
            {
                Assert.That(Step(DapCommands.StepIn).Success, Is.True);
                NextStop();
            }
            Assert.That(Pc, Is.EqualTo(_program.Subroutine));

            Assert.That(Step(DapCommands.StepOut).Success, Is.True);

            AssertStepEndedAt(_program.AfterCall);
        }

        /// <summary>Step out of an inner call stops one frame further out, not at the first return.</summary>
        [Test]
        public void StepOut_OfAnInnerCall_StopsOneFrameFurtherOut()
        {
            // From the loop, so that the first arrival is in the first call.
            PauseAt(_program.Call);
            RunTo(_program.InnerCall);
            int frames = _client.StackTrace().StackFrames.Count;
            uint? stack = StackPointer();
            RunTo(_program.InnerCall);
            Assert.That(_client.StackTrace().StackFrames, Has.Count.EqualTo(frames + 1), "in the second call now");

            Assert.That(Step(DapCommands.StepOut).Success, Is.True);

            AssertStepEndedAt(_program.AfterInnerCall);
            Assert.That(_client.StackTrace().StackFrames, Has.Count.EqualTo(frames));
            Assert.That(StackPointer(), Is.EqualTo(stack), "in the frame of the first call");
        }

        /// <summary>A step while the machine runs is refused, and nothing is told as stopped.</summary>
        [Test]
        public void AStep_WhileTheMachineRuns_IsRefused()
        {
            string[] steps = { DapCommands.Next, DapCommands.StepIn, DapCommands.StepOut };
            for (int i = 0; i < steps.Length; i++)
            {
                DapResponse answer = Step(steps[i]);
                Assert.That(answer.Success, Is.False, steps[i]);
                Assert.That(answer.Message, Does.Contain("running"));
            }
            Assert.That(_engine.AutoRun, Is.True, "the machine runs on");
            Assert.That(_stops, Is.Empty);
        }

        /// <summary>The call stack can be read while the program calls and returns all the time.</summary>
        [Test]
        public void TheCallStack_CanBeReadWhileTheMachineRuns()
        {
            for (int i = 0; i < 300; i++)
            {
                DapResponse answer = _client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
                Assert.That(answer.Success, Is.True, "request " + i + ": " + answer.Message);
            }
        }

        /// <summary>By source line, step over goes to the next line and step in to the subroutine's.</summary>
        [Test]
        public void AStepBySourceLine_RunsToAnotherLine()
        {
            const int CallLine = 10;
            const int NextLine = 11;
            const int SubroutineLine = 20;
            SymbolTableBuilder lines = new SymbolTableBuilder();
            lines.AddSourceLine("test.asm", CallLine, _program.Loop);
            lines.AddSourceLine("test.asm", NextLine, _program.AfterCall);
            lines.AddSourceLine("test.asm", SubroutineLine, _program.Subroutine);
            _engine.Invoke(() => _machine.Cpu.SymbolProvider = new Lines(lines.Freeze()));
            PauseAt(_program.Loop);

            // No granularity: the protocol's default is by statement.
            _client.Next();
            AssertStepEndedAt(_program.AfterCall);

            RunTo(_program.Loop);
            _client.StepIn();
            AssertStepEndedAt(_program.Subroutine);
        }

        private sealed class Lines : FrozenTableSymbolProviderBase
        {
            public Lines(FrozenSymbolTable table)
                : base(table, new SymbolModule[0], new[] { new SourceFileEntry("test.asm", "test.asm", 0, "test") })
            {
            }

            public override string Name => "test lines";
        }
    }
}
