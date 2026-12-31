//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#nullable enable

using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Dap.Server.Hosting;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// A program assembled with cc65 is debugged by its source lines, the way an editor does it: over TCP, on a
    /// C64 that has started up with its own ROMs.
    /// </summary>
    [TestFixture]
    public sealed class C64SourceDebugTests
    {
        private const uint BorderColour = 0xD020;

        // BASIC: $80 when no program runs.
        private const uint MessageFlag = 0x009D;

        private static readonly string Program = Path.Combine(TestContext.CurrentContext.TestDirectory, "Cc65", "border.prg");
        private static readonly string Source = Path.Combine(TestContext.CurrentContext.TestDirectory, "Cc65", "border.s");

        private C64Machine _c64 = null!;
        private DapDebugSession _session = null!;
        private TcpTransport _transport = null!;
        private DapClient _client = null!;

        [SetUp]
        public void SetUp()
        {
            _c64 = C64TestSupport.BuildBootMachine();
            for (int i = 0; i < 40; i++) _c64.Run(100_000);
            // The test runs the machine itself, so the debugger only has to know that somebody does.
            _session = new DapDebugSession(new DapSessionOptions { AdapterId = "c64-source-test" }) { MachineHost = new Host() };
            _session.Attach(_c64);
            _session.StartTcp(0);
            _transport = new TcpTransport("127.0.0.1", _session.TcpPort);
            _client = new DapClient(_transport);
            _transport.Open();
        }

        [TearDown]
        public void TearDown()
        {
            _client.Dispose();
            _transport.Dispose();
            _session.Dispose();
            _c64.Dispose();
        }

        /// <summary>
        /// Launch with a break point in the source, stop there, step by line, into and over a routine, and go on.
        /// </summary>
        [Test]
        public void Launch_BreakPointInTheSource_AndSteps()
        {
            Ask(DapCommands.Initialize, new InitializeRequest { AdapterId = "c64-source-test" });
            Ask(DapCommands.Launch, new LaunchRequest { Program = Program });
            SetBreakpointsResponseBody set = DapClient.DeserializeBody<SetBreakpointsResponseBody>(Ask(DapCommands.SetBreakpoints, new SetBreakpointsRequest
            {
                Source = new Source { Path = Source },
                Breakpoints = new List<SourceBreakpoint> { new SourceBreakpoint { Line = 7 } },
            }));
            Assert.That(set.Breakpoints[0].Verified, Is.True, set.Breakpoints[0].Message);
            Ask(DapCommands.ConfigurationDone, new object());

            // BASIC reads RUN, and the program starts at "lda #COLOR_BLACK".
            RunToStop();
            AssertStandsAt(7);

            Step(DapCommands.Next);
            AssertStandsAt(8);
            Step(DapCommands.Next);
            AssertStandsAt(9);
            Step(DapCommands.Next);
            AssertStandsAt(11);

            // Into next_colour: its first line puts the colour on the border.
            Step(DapCommands.StepIn);
            AssertStandsAt(17);
            Step(DapCommands.Next);
            AssertStandsAt(18);
            Assert.That(_c64.Peek(BorderColour) & 0x0F, Is.EqualTo(0));
            Step(DapCommands.StepOut);
            AssertStandsAt(12);

            // Over the wait for the bottom of the picture.
            Step(DapCommands.Next);
            AssertStandsAt(13);
        }

        /// <summary>
        /// The program is changed and launched again while it runs, as one does all day: it stops at the break point
        /// again, though a running program reads no RUN.
        /// </summary>
        [Test]
        public void Launch_WhileTheProgramRuns_StartsItAgain()
        {
            Assert.That(ProgramFileLoader.TryLoad(_c64, Program, autoRun: true, out string problem), Is.True, problem);
            for (int i = 0; i < 10; i++) _c64.Run(100_000);
            Assert.That(_c64.Peek(MessageFlag), Is.Zero, "the program runs");

            Ask(DapCommands.Initialize, new InitializeRequest { AdapterId = "c64-source-test" });
            Ask(DapCommands.Launch, new LaunchRequest { Program = Program });
            Ask(DapCommands.SetBreakpoints, new SetBreakpointsRequest
            {
                Source = new Source { Path = Source },
                Breakpoints = new List<SourceBreakpoint> { new SourceBreakpoint { Line = 7 } },
            });
            Ask(DapCommands.ConfigurationDone, new object());
            RunToStop();
            AssertStandsAt(7);
        }

        /// <summary>
        /// Outside the program, in the ROM, the call stack has no source line; loading a program without a debug file
        /// takes the names of the one before away.
        /// </summary>
        [Test]
        public void InTheRom_NoSource_AndTheNextProgramHasNoNames()
        {
            Assert.That(ProgramFileLoader.TryLoad(_c64, Program, autoRun: false, out string problem), Is.True, problem);
            Assert.That(_c64.Cpu.SymbolProvider!.TryResolveName("next_colour", out _), Is.True);
            Ask(DapCommands.Pause, new PauseRequest { ThreadId = 1 });
            RunToStop();
            StackFrame frame = Top();
            Assert.That(frame.Line, Is.Zero, "the C64 waits for a key in its ROM");
            Assert.That(frame.Source, Is.Null);

            string folder = C64TestSupport.MakeFolderWithFile("poke.prg", C64TestSupport.BasicPokeProgram);
            try
            {
                Assert.That(ProgramFileLoader.TryLoad(_c64, Path.Combine(folder, "poke.prg"), autoRun: false, out problem), Is.True, problem);
                Assert.That(_c64.Cpu.SymbolProvider, Is.Null);
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        private sealed class Host : IDapMachineHost
        {
            public bool IsRunning { get; private set; } = true;

            public void SetRunning(bool run) => IsRunning = run;

            public void RunBetweenSlices(DapMachineWork work) => work();
        }

        private DapResponse Ask<T>(string command, T arguments)
        {
            DapResponse answer = _client.SendRequest(command, arguments);
            Assert.That(answer.Success, Is.True, command + ": " + answer.Message);
            return answer;
        }

        private void Step(string command)
        {
            Ask(command, new NextRequest { ThreadId = 1 });
            RunToStop();
        }

        private void RunToStop()
        {
            for (int i = 0; i < 60 && _c64.Cpu.StopMode == StopMode.NONE; i++) _c64.Run(100_000);
            Assert.That(_c64.Cpu.StopMode, Is.Not.EqualTo(StopMode.NONE), "the program did not stop");
        }

        private void AssertStandsAt(int line)
        {
            StackFrame frame = Top();
            Assert.That(frame.Line, Is.EqualTo(line), frame.Name);
            Assert.That(frame.Source!.Path, Is.EqualTo(Source));
        }

        private StackFrame Top()
            => DapClient.DeserializeBody<StackTraceResponseBody>(Ask(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 })).StackFrames[0];
    }
}
