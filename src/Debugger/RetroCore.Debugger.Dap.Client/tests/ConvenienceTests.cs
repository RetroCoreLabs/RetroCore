//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Tests.Fakes;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using RetroCore.Debugger.Dap.Protocol.Types;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Client.Tests
{
    /// <summary>
    /// Verifies every <see cref="DapClientConvenience"/> extension method sends
    /// the correct DAP command name and shapes its arguments as expected.
    /// Uses a <see cref="FakeRequestSink"/> that captures each outgoing request
    /// so tests can assert on the command string and argument fields.
    /// </summary>
    [TestFixture]
    public class ConvenienceTests
    {
        private FakeRequestSink _sink = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;

        [SetUp]
        public void Setup()
        {
            _sink = new FakeRequestSink();
            _transport = new InProcessTransport(_sink);
            _client = new DapClient(_transport);
            _transport.Open();
        }

        [TearDown]
        public void Teardown()
        {
            _client.Dispose();
            _transport.Dispose();
        }

        private TArgs LastArgs<TArgs>() where TArgs : class
        {
            Assert.That(_sink.Received, Is.Not.Empty);
            object? raw = _sink.Received[_sink.Received.Count - 1].Arguments;
            if (raw is TArgs direct) return direct;
            // In-proc path, DapClient passes Arguments as typed object; if not, round-trip.
            string json = JsonSerializer.Serialize(raw, DapJsonOptions.Default);
            return JsonSerializer.Deserialize<TArgs>(json, DapJsonOptions.Default)!;
        }

        // ── session ──────────────────────────────────────────────────────
        [Test]
        public void Initialize_SendsCorrectCommandAndAdapterId()
        {
            _sink.Responder = r => new DapResponse
            {
                RequestSeq = r.Seq,
                Command = r.Command,
                Success = true,
                Body = new Capabilities { SupportsConfigurationDoneRequest = true }
            };
            _client.Initialize(adapterId: "abc", clientId: "c-id", clientName: "c-name");
            Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.Initialize));
            InitializeRequest args = LastArgs<InitializeRequest>();
            Assert.That(args.AdapterId, Is.EqualTo("abc"));
            Assert.That(args.ClientId, Is.EqualTo("c-id"));
            Assert.That(args.ClientName, Is.EqualTo("c-name"));
        }

        [Test]
        public void Launch_PassesStopOnEntryAndNoDebugAndProgram()
        {
            _client.Launch(stopOnEntry: true, noDebug: false, program: "/tmp/rom.bin");
            Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.Launch));
            LaunchRequest args = LastArgs<LaunchRequest>();
            Assert.That(args.StopOnEntry, Is.True);
            Assert.That(args.NoDebug, Is.False);
            Assert.That(args.Program, Is.EqualTo("/tmp/rom.bin"));
        }

        [Test]
        public void Attach_SendsAttachCommand()
        {
            _client.Attach();
            Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.Attach));
        }

        [Test]
        public void ConfigurationDone_SendsCorrectCommand()
        {
            _client.ConfigurationDone();
            Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.ConfigurationDone));
        }

        [Test]
        public void Disconnect_PassesFlags()
        {
            _client.Disconnect(terminateDebuggee: true, restart: false);
            Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.Disconnect));
            DisconnectRequest args = LastArgs<DisconnectRequest>();
            Assert.That(args.TerminateDebuggee, Is.True);
            Assert.That(args.Restart, Is.False);
        }

        [Test]
        public void Terminate_PassesRestart()
        {
            _client.Terminate(restart: true);
            Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.Terminate));
            TerminateRequest args = LastArgs<TerminateRequest>();
            Assert.That(args.Restart, Is.True);
        }

        [Test]
        public void Restart_SendsRestart() { _client.Restart(); Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.Restart)); }

        // ── execution ────────────────────────────────────────────────────
        [Test]
        public void Continue_PassesThreadId_DefaultsTo1()
        {
            _sink.Responder = r => new DapResponse { RequestSeq = r.Seq, Command = r.Command, Success = true, Body = new Protocol.Responses.ContinueResponseBody() };
            _client.Continue();
            ContinueRequest args = LastArgs<ContinueRequest>();
            Assert.That(args.ThreadId, Is.EqualTo(1));
            Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.Continue));
        }

        [Test]
        public void Continue_ExplicitThreadId_PassedThrough()
        {
            _sink.Responder = r => new DapResponse { RequestSeq = r.Seq, Command = r.Command, Success = true, Body = new Protocol.Responses.ContinueResponseBody() };
            _client.Continue(threadId: 42, singleThread: true);
            ContinueRequest args = LastArgs<ContinueRequest>();
            Assert.That(args.ThreadId, Is.EqualTo(42));
            Assert.That(args.SingleThread, Is.True);
        }

        [Test]
        public void Next_PassesGranularity()
        {
            _client.Next(threadId: 1, granularity: SteppingGranularity.Instruction);
            NextRequest args = LastArgs<NextRequest>();
            Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.Next));
            Assert.That(args.Granularity, Is.EqualTo(SteppingGranularity.Instruction));
        }

        [Test]
        public void StepIn_PassesTargetIdAndGranularity()
        {
            _client.StepIn(threadId: 1, targetId: 7, granularity: SteppingGranularity.Line);
            StepInRequest args = LastArgs<StepInRequest>();
            Assert.That(args.TargetId, Is.EqualTo(7));
            Assert.That(args.Granularity, Is.EqualTo(SteppingGranularity.Line));
        }

        [Test]
        public void StepOut_SendsCorrectCommand()
        {
            _client.StepOut();
            Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.StepOut));
        }

        [Test]
        public void Pause_SendsCorrectThreadId()
        {
            _client.Pause(threadId: 99);
            Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.Pause));
            PauseRequest args = LastArgs<PauseRequest>();
            Assert.That(args.ThreadId, Is.EqualTo(99));
        }

        [Test]
        public void StepBack_SendsCorrectCommand()
        {
            _client.StepBack();
            Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.StepBack));
        }

        [Test]
        public void ReverseContinue_SendsCorrectCommand()
        {
            _client.ReverseContinue();
            Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.ReverseContinue));
        }

        // ── breakpoints ──────────────────────────────────────────────────
        [Test]
        public void SetInstructionBreakpoints_PackagesParamsArray()
        {
            _sink.Responder = r => new DapResponse { RequestSeq = r.Seq, Command = r.Command, Success = true, Body = new Protocol.Responses.SetBreakpointsResponseBody() };
            _client.SetInstructionBreakpoints(
                new InstructionBreakpoint { InstructionReference = "0x100" },
                new InstructionBreakpoint { InstructionReference = "0x200" });
            SetInstructionBreakpointsRequest args = LastArgs<SetInstructionBreakpointsRequest>();
            Assert.That(args.Breakpoints, Has.Count.EqualTo(2));
        }

        [Test]
        public void SetDataBreakpoints_PassesAccessTypeAndAddressSpace()
        {
            _sink.Responder = r => new DapResponse { RequestSeq = r.Seq, Command = r.Command, Success = true, Body = new Protocol.Responses.SetBreakpointsResponseBody() };
            _client.SetDataBreakpoints(new DataBreakpoint { DataId = "0x1000", AccessType = DapDataAccessType.Write, AddressSpace = DapDataAddressSpace.Physical });
            SetDataBreakpointsRequest args = LastArgs<SetDataBreakpointsRequest>();
            Assert.That(args.Breakpoints![0].AccessType, Is.EqualTo(DapDataAccessType.Write));
            Assert.That(args.Breakpoints[0].AddressSpace, Is.EqualTo(DapDataAddressSpace.Physical));
        }

        [Test]
        public void DataBreakpointInfo_MapsAddressSpaceToLibdapMode()
        {
            _sink.Responder = r => new DapResponse { RequestSeq = r.Seq, Command = r.Command, Success = true, Body = new Protocol.Responses.DataBreakpointInfoResponseBody() };
            _client.DataBreakpointInfo("0x2000", addressSpace: DapDataAddressSpace.Physical);
            DataBreakpointInfoRequest args = LastArgs<DataBreakpointInfoRequest>();
            Assert.That(args.Mode, Is.EqualTo("physical"));
        }

        [Test]
        public void DataBreakpointInfo_Default_IsVirtual()
        {
            _sink.Responder = r => new DapResponse { RequestSeq = r.Seq, Command = r.Command, Success = true, Body = new Protocol.Responses.DataBreakpointInfoResponseBody() };
            _client.DataBreakpointInfo("0x2000");
            DataBreakpointInfoRequest args = LastArgs<DataBreakpointInfoRequest>();
            Assert.That(args.Mode, Is.EqualTo("virtual"));
        }

        // ── inspection ───────────────────────────────────────────────────
        [Test]
        public void Threads_SendsThreadsCommand()
        {
            _sink.Responder = r => new DapResponse { RequestSeq = r.Seq, Command = r.Command, Success = true, Body = new Protocol.Responses.ThreadsResponseBody() };
            _client.Threads();
            Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.Threads));
        }

        [Test]
        public void StackTrace_PassesStartAndLevels()
        {
            _sink.Responder = r => new DapResponse { RequestSeq = r.Seq, Command = r.Command, Success = true, Body = new Protocol.Responses.StackTraceResponseBody() };
            _client.StackTrace(threadId: 2, startFrame: 5, levels: 10);
            StackTraceRequest args = LastArgs<StackTraceRequest>();
            Assert.That(args.ThreadId, Is.EqualTo(2));
            Assert.That(args.StartFrame, Is.EqualTo(5));
            Assert.That(args.Levels, Is.EqualTo(10));
        }

        [Test]
        public void Scopes_PassesFrameId()
        {
            _sink.Responder = r => new DapResponse { RequestSeq = r.Seq, Command = r.Command, Success = true, Body = new Protocol.Responses.ScopesResponseBody() };
            _client.Scopes(frameId: 7);
            ScopesRequest args = LastArgs<ScopesRequest>();
            Assert.That(args.FrameId, Is.EqualTo(7));
        }

        [Test]
        public void Variables_PassesFilterAndPaging()
        {
            _sink.Responder = r => new DapResponse { RequestSeq = r.Seq, Command = r.Command, Success = true, Body = new Protocol.Responses.VariablesResponseBody() };
            _client.Variables(variablesReference: 100, filter: DapVariableFilter.Indexed, start: 0, count: 50);
            VariablesRequest args = LastArgs<VariablesRequest>();
            Assert.That(args.VariablesReference, Is.EqualTo(100));
            Assert.That(args.Filter, Is.EqualTo(DapVariableFilter.Indexed));
        }

        [Test]
        public void SetVariable_SendsExactArgs()
        {
            _sink.Responder = r => new DapResponse { RequestSeq = r.Seq, Command = r.Command, Success = true, Body = new Protocol.Responses.SetVariableResponseBody() };
            _client.SetVariable(1, "A", "0x42");
            SetVariableRequest args = LastArgs<SetVariableRequest>();
            Assert.That(args.Name, Is.EqualTo("A"));
            Assert.That(args.Value, Is.EqualTo("0x42"));
        }

        [Test]
        public void Evaluate_DefaultsToReplContext()
        {
            _sink.Responder = r => new DapResponse { RequestSeq = r.Seq, Command = r.Command, Success = true, Body = new Protocol.Responses.EvaluateResponseBody() };
            _client.Evaluate("expr");
            EvaluateRequest args = LastArgs<EvaluateRequest>();
            Assert.That(args.Context, Is.EqualTo(DapEvaluationContext.Repl));
            Assert.That(args.Expression, Is.EqualTo("expr"));
        }

        // ── memory ───────────────────────────────────────────────────────
        [Test]
        public void ReadMemory_PassesCountAndOffset()
        {
            _sink.Responder = r => new DapResponse { RequestSeq = r.Seq, Command = r.Command, Success = true, Body = new Protocol.Responses.ReadMemoryResponseBody { Data = "" } };
            _client.ReadMemory("0x1000", count: 16, offset: 4);
            ReadMemoryRequest args = LastArgs<ReadMemoryRequest>();
            Assert.That(args.Count, Is.EqualTo(16));
            Assert.That(args.Offset, Is.EqualTo(4));
            Assert.That(args.MemoryReference, Is.EqualTo("0x1000"));
        }

        [Test]
        public void WriteMemory_PassesBase64Payload()
        {
            _sink.Responder = r => new DapResponse { RequestSeq = r.Seq, Command = r.Command, Success = true, Body = new Protocol.Responses.WriteMemoryResponseBody() };
            _client.WriteMemory("0x1000", "AABBCC", allowPartial: true);
            WriteMemoryRequest args = LastArgs<WriteMemoryRequest>();
            Assert.That(args.Data, Is.EqualTo("AABBCC"));
            Assert.That(args.AllowPartial, Is.True);
        }

        [Test]
        public void Disassemble_PassesCountAndResolveSymbols()
        {
            _sink.Responder = r => new DapResponse { RequestSeq = r.Seq, Command = r.Command, Success = true, Body = new Protocol.Responses.DisassembleResponseBody() };
            _client.Disassemble("0x1000", instructionCount: 32, resolveSymbols: false);
            DisassembleRequest args = LastArgs<DisassembleRequest>();
            Assert.That(args.InstructionCount, Is.EqualTo(32));
            Assert.That(args.ResolveSymbols, Is.False);
        }

        // ── libdap custom ────────────────────────────────────────────────
        [Test]
        public void ConsoleEnable_PassesTerminalAndEnable()
        {
            _client.ConsoleEnable(terminal: 192, enable: true);
            ConsoleEnableRequest args = LastArgs<ConsoleEnableRequest>();
            Assert.That(args.Terminal, Is.EqualTo(192));
            Assert.That(args.Enable, Is.True);
        }

        [Test]
        public void ConsoleWrite_PassesHexFlag()
        {
            _client.ConsoleWrite(terminal: 192, input: "0d0a", hex: true);
            ConsoleWriteRequest args = LastArgs<ConsoleWriteRequest>();
            Assert.That(args.Hex, Is.True);
            Assert.That(args.Input, Is.EqualTo("0d0a"));
        }

        [Test]
        public void SymbolList_SendsCorrectCommand()
        {
            _sink.Responder = r => new DapResponse { RequestSeq = r.Seq, Command = r.Command, Success = true, Body = new Protocol.Responses.SymbolListResponseBody() };
            _client.SymbolList();
            Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.SymbolList));
        }

        // ── inspection tail ──────────────────────────────────────────────
        [Test]
        public void ExceptionInfo_PassesThreadId()
        {
            _sink.Responder = r => new DapResponse { RequestSeq = r.Seq, Command = r.Command, Success = true, Body = new Protocol.Responses.ExceptionInfoResponseBody() };
            _client.ExceptionInfo(threadId: 5);
            ExceptionInfoRequest args = LastArgs<ExceptionInfoRequest>();
            Assert.That(args.ThreadId, Is.EqualTo(5));
        }

        [Test]
        public void Modules_SendsCorrectCommand()
        {
            _sink.Responder = r => new DapResponse { RequestSeq = r.Seq, Command = r.Command, Success = true, Body = new Protocol.Responses.ModulesResponseBody() };
            _client.Modules();
            Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.Modules));
        }

        [Test]
        public void LoadedSources_SendsCorrectCommand()
        {
            _sink.Responder = r => new DapResponse { RequestSeq = r.Seq, Command = r.Command, Success = true, Body = new Protocol.Responses.LoadedSourcesResponseBody() };
            _client.LoadedSources();
            Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.LoadedSources));
        }
    }
}
