//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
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
        /// Launched with the wish to stand at entry, the program is started and stands at its first instruction, not in
        /// the ROM; also when another program runs, and then the C64 is switched off and on first.
        /// </summary>
        /// <param name="whileItRuns">Whether the program runs already.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void Launch_StopOnEntry_StandsAtTheFirstInstruction(bool whileItRuns)
        {
            if (whileItRuns)
            {
                Assert.That(ProgramFileLoader.TryLoad(_c64, Program, autoRun: true, out string problem), Is.True, problem);
                for (int i = 0; i < 10; i++) _c64.Run(100_000);
                Assert.That(_c64.Peek(MessageFlag), Is.Zero, "the program runs");
            }
            List<StoppedEventBody> stops = new List<StoppedEventBody>();
            using ManualResetEventSlim told = new ManualResetEventSlim();
            _client.Stopped += body =>
            {
                lock (stops) stops.Add(body);
                told.Set();
            };

            Ask(DapCommands.Initialize, new InitializeRequest { AdapterId = "c64-source-test" });
            Ask(DapCommands.Launch, new LaunchRequest { Program = Program, StopOnEntry = true });
            Ask(DapCommands.ConfigurationDone, new object());
            RunToStop();

            AssertStandsAt(7);
            Assert.That(told.Wait(TimeSpan.FromSeconds(10)), Is.True, "the client is told");
            lock (stops)
            {
                Assert.That(stops, Has.Count.EqualTo(1));
                Assert.That(stops[0].Reason, Is.EqualTo(DapStopReason.Entry));
            }

            // It goes on from there as from any other stop.
            Step(DapCommands.Next);
            AssertStandsAt(8);
        }

        /// <summary>
        /// A program in BASIC alone has no first instruction of its own: it is loaded and not started.
        /// </summary>
        [Test]
        public void AProgramWithoutSys_HasNoStartAddress()
        {
            string folder = C64TestSupport.MakeFolderWithFile("poke.prg", C64TestSupport.BasicPokeProgram);
            try
            {
                Assert.That(((IProgramStartAddress)_c64).TryFindProgramStart(Path.Combine(folder, "poke.prg"), out _), Is.False);
                Assert.That(((IProgramStartAddress)_c64).TryFindProgramStart(Path.Combine(folder, "none.prg"), out _), Is.False);
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
            Assert.That(((IProgramStartAddress)_c64).TryFindProgramStart(Program, out uint start), Is.True);
            Assert.That(start, Is.EqualTo(2061u));
        }

        /// <summary>
        /// The number after SYS is read as BASIC reads it; a sum is not worked out, and then no address is given.
        /// </summary>
        /// <param name="statement">What stands after SYS.</param>
        /// <param name="expected">The address, or -1 for none.</param>
        [TestCase("2061", 2061)]
        [TestCase(" (2061)", 2061)]
        [TestCase("20 61:", 2061)]
        [TestCase("2061 GAME", 2061)]
        [TestCase("2061\u00AA3", -1)]
        [TestCase("2061.5", -1)]
        [TestCase("70000", -1)]
        [TestCase("A", -1)]
        public void TheNumberAfterSys(string statement, int expected)
        {
            byte[] file = new byte[8 + statement.Length];
            new byte[] { 0x01, 0x08, 0x0B, 0x08, 0x0A, 0x00, 0x9E }.CopyTo(file, 0);
            for (int i = 0; i < statement.Length; i++) file[7 + i] = (byte)statement[i];
            string folder = C64TestSupport.MakeFolderWithFile("sys.prg", file);
            try
            {
                bool found = ((IProgramStartAddress)_c64).TryFindProgramStart(Path.Combine(folder, "sys.prg"), out uint address);
                Assert.That(found ? (int)address : -1, Is.EqualTo(expected));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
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
