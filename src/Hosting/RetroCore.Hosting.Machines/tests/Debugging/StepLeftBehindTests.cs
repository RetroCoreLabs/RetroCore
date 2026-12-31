//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Concurrent;
using System.Threading;
using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Transport;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Dap.Server.Hosting;
using RetroCore.Debugger.Dap.Server.Monitoring;
using RetroCore.Debugger.Symbols;
using RetroCore.Debugger.Symbols.Internal;
using RetroCore.Machines.Base;

namespace RetroCore.Hosting.Machines.Tests.Debugging
{
    /// <summary>
    /// A client goes while its step is still under way. The stop the step waited for goes with it: nobody is
    /// there to let the machine run again.
    /// </summary>
    /// <remarks>
    /// The test runs the machine itself, and only after the client has gone, so the step can never be
    /// done before that.
    /// </remarks>
    [TestFixtureSource(typeof(CallProgram), nameof(CallProgram.All))]
    public class StepLeftBehindTests
    {
        // Far more than it takes to notice that a client has gone, also on a busy computer.
        private const int GoneTimeoutMs = 20_000;

        /// <summary>The kinds of step that let the machine run.</summary>
        public enum StepKind
        {
            /// <summary>Over the call in the loop.</summary>
            Over,

            /// <summary>Out of the subroutine.</summary>
            Out,

            /// <summary>To another source line.</summary>
            ByLine,
        }

        private readonly CallProgram _program;
        private MachineBase _machine = null!;
        private Host _host = null!;
        private DapDebugSession _session = null!;
        private TcpTransport _transport = null!;
        private DapClient _client = null!;
        private BlockingCollection<StoppedEventBody> _stops = null!;

        /// <summary>Tests one CPU.</summary>
        /// <param name="program">The program on that CPU.</param>
        public StepLeftBehindTests(CallProgram program)
        {
            _program = program;
        }

        private uint Pc => _machine.Cpu.BreakpointAddress;

        /// <summary>Makes the machine and connects.</summary>
        [SetUp]
        public void SetUp()
        {
            _machine = _program.Make();
            _host = new Host();
            _session = new DapDebugSession();
            _session.Attach(_machine);
            _session.MachineHost = _host;
            _session.StartTcp(0);
            _stops = new BlockingCollection<StoppedEventBody>();
            _transport = new TcpTransport("127.0.0.1", _session.TcpPort);
            _client = new DapClient(_transport);
            _client.Stopped += body => _stops.Add(body);
            _transport.Open();
        }

        /// <summary>Stops everything.</summary>
        [TearDown]
        public void TearDown()
        {
            _client.Dispose();
            _transport.Dispose();
            _session.Dispose();
            _stops.Dispose();
        }

        private void RunWhileLetRun()
        {
            for (int i = 0; i < 100 && _host.IsRunning; i++) _machine.Run(100);
        }

        private void RunTo(uint address)
        {
            _client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "0x" + address.ToString("X") });
            _client.Continue();
            RunWhileLetRun();
            Assert.That(Pc, Is.EqualTo(address));
            Assert.That(_stops.TryTake(out _, GoneTimeoutMs), Is.True);
            _client.SetInstructionBreakpoints();
        }

        // Stands where the step begins, asks for it, and leaves the machine about to run.
        private uint BeginStep(StepKind kind)
        {
            uint end = _program.AfterCall;
            switch (kind)
            {
                case StepKind.Over:
                    RunTo(_program.Call);
                    _client.Next(1, SteppingGranularity.Instruction);
                    break;
                case StepKind.Out:
                    RunTo(_program.Subroutine);
                    _client.StepOut();
                    break;
                default:
                    SymbolTableBuilder lines = new SymbolTableBuilder();
                    lines.AddSourceLine("test.asm", 10, _program.Loop);
                    lines.AddSourceLine("test.asm", 11, _program.AfterCall);
                    _machine.Cpu.SymbolProvider = new Lines(lines.Freeze());
                    RunTo(_program.Loop);
                    _client.Next();
                    break;
            }
            Assert.That(_host.IsRunning, Is.True, "the step is under way");
            Assert.That(_stops, Is.Empty);
            return end;
        }

        // A clean leave says goodbye first; the other way the connection is just gone.
        private void Leave(DapClient client, TcpTransport transport, bool clean)
        {
            int before = Gone();
            if (clean) client.Disconnect();
            transport.Dispose();
            Assert.That(SpinWait.SpinUntil(() => Gone() > before, GoneTimeoutMs), Is.True, "the session has seen the client go");
        }

        private int Gone()
        {
            DapActivityEntry[] entries = _session.ActivityLog.GetSnapshot();
            int gone = 0;
            for (int i = 0; i < entries.Length; i++)
            {
                if (entries[i].Command == "client.disconnected") gone++;
            }
            return gone;
        }

        private void AssertTheMachineRunsOn()
        {
            long before = _machine.Cpu.TotalInstructionsExecuted;
            RunWhileLetRun();
            Assert.That(_host.IsRunning, Is.True, "nobody is there to let the machine run again; it stands at " + Pc.ToString("X"));
            Assert.That(_machine.Cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(_machine.Cpu.TotalInstructionsExecuted, Is.GreaterThan(before + 100));
        }

        /// <summary>The only client goes: the machine runs on.</summary>
        /// <param name="kind">The step that is under way.</param>
        /// <param name="clean">Whether the client says goodbye.</param>
        [Test]
        public void TheClientGoes_TheMachineRunsOn([Values] StepKind kind, [Values] bool clean)
        {
            BeginStep(kind);

            Leave(_client, _transport, clean);

            AssertTheMachineRunsOn();
        }

        /// <summary>A second client stays: the step of the first is no stop of the second.</summary>
        /// <param name="kind">The step that is under way.</param>
        /// <param name="clean">Whether the first client says goodbye.</param>
        [Test]
        public void TheClientGoes_AndASecondOneStays_TheMachineRunsOn([Values] StepKind kind, [Values] bool clean)
        {
            using TcpTransport secondTransport = new TcpTransport("127.0.0.1", _session.TcpPort);
            using DapClient second = new DapClient(secondTransport);
            secondTransport.Open();
            second.Threads();
            BeginStep(kind);

            Leave(_client, _transport, clean);

            AssertTheMachineRunsOn();
            second.Threads();
        }

        /// <summary>The client that goes is not the one whose step is under way: the step ends as it should.</summary>
        /// <param name="kind">The step that is under way.</param>
        /// <param name="clean">Whether the other client says goodbye.</param>
        [Test]
        public void AnotherClientGoes_TheStepGoesOn([Values] StepKind kind, [Values] bool clean)
        {
            using TcpTransport secondTransport = new TcpTransport("127.0.0.1", _session.TcpPort);
            using DapClient second = new DapClient(secondTransport);
            secondTransport.Open();
            second.Threads();
            uint end = BeginStep(kind);

            Leave(second, secondTransport, clean);

            RunWhileLetRun();
            Assert.That(_stops.TryTake(out StoppedEventBody? stop, GoneTimeoutMs), Is.True, "no stop was told");
            Assert.That(stop!.Reason, Is.EqualTo(DapStopReason.Step));
            Assert.That(Pc, Is.EqualTo(end));
            Assert.That(_host.IsRunning, Is.False);
        }

        /// <summary>A client on another kind of connection goes without a word.</summary>
        /// <param name="kind">The kind of connection.</param>
        [Test]
        public void AClientOnAnotherKindOfConnectionGoes_TheMachineRunsOn([Values("unix", "pipe", "stdio", "this program")] string kind)
        {
            RunTo(_program.Call);
            string name = "rc-" + System.Guid.NewGuid().ToString("N")[..12];
            using System.IO.Pipes.AnonymousPipeServerStream toSession = new System.IO.Pipes.AnonymousPipeServerStream(System.IO.Pipes.PipeDirection.Out);
            using System.IO.Pipes.AnonymousPipeServerStream fromSession = new System.IO.Pipes.AnonymousPipeServerStream(System.IO.Pipes.PipeDirection.In);
            IDapTransport transport;
            switch (kind)
            {
                case "unix":
                    string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), name);
                    _session.StartUnixSocket(path);
                    transport = new UnixSocketTransport(path);
                    break;
                case "pipe":
                    _session.StartNamedPipe(name);
                    transport = new NamedPipeTransport(name);
                    break;
                case "stdio":
                    _session.StartStdio(
                        new System.IO.Pipes.AnonymousPipeClientStream(System.IO.Pipes.PipeDirection.In, toSession.ClientSafePipeHandle),
                        new System.IO.Pipes.AnonymousPipeClientStream(System.IO.Pipes.PipeDirection.Out, fromSession.ClientSafePipeHandle));
                    transport = new StdioTransport(fromSession, toSession);
                    break;
                default:
                    transport = new InProcessTransport(_session);
                    break;
            }
            DapClient other = new DapClient(transport);
            transport.Open();
            other.Next(1, SteppingGranularity.Instruction);
            Assert.That(_session.HasBreakpoints, Is.True, "the step waits for its end");

            other.Dispose();
            transport.Dispose();
            if (kind == "stdio") toSession.Dispose();

            // Nothing of the step is left once the session has seen the client go.
            SpinWait.SpinUntil(() => !_session.HasBreakpoints, GoneTimeoutMs);
            AssertTheMachineRunsOn();
        }

        /// <summary>The step of a debugger window in the same program is not the client's: it ends as it should.</summary>
        /// <param name="clean">Whether the client says goodbye.</param>
        [Test]
        public void AClientGoes_TheStepOfTheProgramsOwnWindowGoesOn([Values] bool clean)
        {
            RunTo(_program.Call);
            Assert.That(_session.StepOver(out string? refusal), Is.True, refusal);

            Leave(_client, _transport, clean);

            RunWhileLetRun();
            Assert.That(Pc, Is.EqualTo(_program.AfterCall));
            Assert.That(_host.IsRunning, Is.False);
        }

        /// <summary>A client's own break points are no step: they stay when it goes, as before.</summary>
        [Test]
        public void AClientGoes_ItsBreakpointWhereTheStepWouldEndStays()
        {
            RunTo(_program.Call);
            _client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "0x" + _program.AfterCall.ToString("X") });
            _client.Next(1, SteppingGranularity.Instruction);

            Leave(_client, _transport, clean: false);

            RunWhileLetRun();
            Assert.That(Pc, Is.EqualTo(_program.AfterCall));
        }

        private sealed class Host : IDapMachineHost
        {
            private readonly object _turn = new object();

            public bool IsRunning { get; private set; } = true;

            public void SetRunning(bool run) => IsRunning = run;

            public void RunBetweenSlices(DapMachineWork work)
            {
                lock (_turn) work();
            }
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
