//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Debugger.Abstractions;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using RetroCore.Debugger.Symbols;
using RetroCore.Debugger.Symbols.Internal;

namespace RetroCore.Debugger.Dap.Server.Tests.Handlers
{
    /// <summary>
    /// Break points on a source line, the line of each stack frame and the list of source files, on a
    /// program with a line table made by hand.
    /// </summary>
    /// <remarks>
    /// The program: <c>main</c> at 0x1000 with lines 10, 11 and 14 of <c>main.c</c>, and <c>add</c>
    /// at 0x2000 with line 40 of <c>main.c</c> and line 3 of <c>util.c</c>.
    /// </remarks>
    [TestFixture]
    public class SourceLineTests
    {
        private const string MainPath = "/home/me/prog/main.c";
        private const string UtilPath = "/home/me/prog/util.c";

        private MockMachine _machine = null!;
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;

        [SetUp]
        public void Setup()
        {
            _machine = MockMachine.Create();
            _session = new DapDebugSession();
            _session.Attach(_machine);
            _transport = new InProcessTransport(_session);
            _client = new DapClient(_transport);
            _transport.Open();

            SymbolTableBuilder b = new SymbolTableBuilder();
            b.AddSymbol(Function("main", 0x1000));
            b.AddSourceLine("main.c", 10, 0x1000);
            b.AddSourceLine("main.c", 11, 0x1008);
            b.AddSourceLine("main.c", 14, 0x1010);
            b.AddSymbol(Function("add", 0x2000));
            b.AddSourceLine("main.c", 40, 0x2000);
            b.AddSourceLine("util.c", 3, 0x2008);
            _machine.MockCpu.SymbolProvider = new LineTable(b.Freeze());
        }

        [TearDown]
        public void Teardown()
        {
            _client.Dispose();
            _transport.Dispose();
            _session.Dispose();
        }

        [Test]
        public void LineWithCode_GetsABreakPointAtItsAddress()
        {
            Breakpoint line = SetLines(MainPath, 11).Breakpoints[0];
            Assert.That(line.Verified, Is.True, line.Message);
            Assert.That(line.Line, Is.EqualTo(11));
            Assert.That(line.InstructionReference, Is.EqualTo("0x1008"));
            Assert.That(_session.Breakpoints.Contains(0x1008), Is.True);
        }

        [Test]
        public void LineWithoutCode_MovesToTheNextLineWithCode_AndSaysSo()
        {
            Breakpoint line = SetLines(MainPath, 12).Breakpoints[0];
            Assert.That(line.Verified, Is.True, line.Message);
            Assert.That(line.Line, Is.EqualTo(14));
            Assert.That(_session.Breakpoints.Contains(0x1010), Is.True);
        }

        /// <summary>
        /// Ten lines down is taken, eleven is another part of the program.
        /// </summary>
        [Test]
        public void LineFarFromCode_IsRefused_WithTheNextLineNamed()
        {
            SetBreakpointsResponseBody body = SetLines(MainPath, 30, 29);
            Assert.That(body.Breakpoints[0].Verified, Is.True);
            Assert.That(body.Breakpoints[0].Line, Is.EqualTo(40));
            Assert.That(body.Breakpoints[1].Verified, Is.False);
            Assert.That(body.Breakpoints[1].Message, Does.Contain("40"));
        }

        [Test]
        public void UnknownFile_AndNoSymbols_AreRefusedWithTheReason()
        {
            Breakpoint unknown = SetLines("/home/me/prog/other.c", 3).Breakpoints[0];
            Assert.That(unknown.Verified, Is.False);
            Assert.That(unknown.Message, Does.Contain("other.c"));

            _machine.MockCpu.SymbolProvider = null;
            Breakpoint none = SetLines(MainPath, 10).Breakpoints[0];
            Assert.That(none.Verified, Is.False);
            Assert.That(none.Message, Does.Contain("No symbols"));
            Assert.That(_session.Breakpoints.HasAny, Is.False);
        }

        /// <summary>
        /// A line or a function for a processor or a program there is not is refused, and nothing is set.
        /// </summary>
        /// <param name="processor">
        /// The processor.
        /// </param>
        /// <param name="program">
        /// The program.
        /// </param>
        /// <param name="why">
        /// Part of the reason.
        /// </param>
        [TestCase("nothere", null, "nothere")]
        [TestCase(null, "3", "does not tell programs apart")]
        public void AnotherProcessorOrProgram_IsRefused_ForALineAndAFunction(string? processor, string? program, string why)
        {
            Breakpoint line = Set(MainPath, new SourceBreakpoint { Line = 10, Processor = processor, Program = program }).Breakpoints[0];
            Assert.That(line.Verified, Is.False);
            Assert.That(line.Message, Does.Contain(why));

            Breakpoint function = _client.SetFunctionBreakpoints(new FunctionBreakpoint { Name = "add", Processor = processor, Program = program }).Breakpoints[0];
            Assert.That(function.Verified, Is.False);
            Assert.That(function.Message, Does.Contain(why));
            Assert.That(_session.Breakpoints.HasAny, Is.False);
        }

        [Test]
        public void ConditionThatCannotBeRead_IsRefused()
        {
            Breakpoint line = Set(MainPath, new SourceBreakpoint { Line = 10, Condition = "((" }).Breakpoints[0];
            Assert.That(line.Verified, Is.False);
            Assert.That(line.Message, Is.Not.Empty);
            Assert.That(_session.Breakpoints.HasAny, Is.False);
        }

        /// <summary>
        /// A new list replaces the old one of the same file; a line that stays keeps its number, and
        /// the other file's lines are not touched.
        /// </summary>
        [Test]
        public void NewList_ReplacesOnlyThatFilesLines()
        {
            int? keptId = SetLines(MainPath, 10, 11).Breakpoints[0].Id;
            SetLines(UtilPath, 3);

            SetBreakpointsResponseBody body = SetLines(MainPath, 10);
            Assert.That(body.Breakpoints[0].Id, Is.EqualTo(keptId));
            Assert.That(_session.Breakpoints.Contains(0x1000), Is.True);
            Assert.That(_session.Breakpoints.Contains(0x1008), Is.False);
            Assert.That(_session.Breakpoints.Contains(0x2008), Is.True);
        }

        /// <summary>
        /// Lists of addresses, functions and lines live side by side: emptying one leaves the others.
        /// </summary>
        [Test]
        public void TheThreeKindsOfList_DoNotTakeEachOthersBreakPoints()
        {
            SetLines(MainPath, 11);
            _client.SetFunctionBreakpoints(new FunctionBreakpoint { Name = "add" });
            _client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "0x3000" });
            AssertStops(line: true, function: true, address: true);

            _client.SetInstructionBreakpoints();
            AssertStops(line: true, function: true, address: false);
            _client.SetFunctionBreakpoints();
            AssertStops(line: true, function: false, address: false);
            SetLines(MainPath);
            AssertStops(line: false, function: false, address: false);
        }

        /// <summary>
        /// The same address in all three lists: the break point goes with the last of them.
        /// </summary>
        [Test]
        public void OneAddressInThreeLists_StaysUntilTheLastLetsGo()
        {
            SetLines(MainPath, 10);
            _client.SetFunctionBreakpoints(new FunctionBreakpoint { Name = "main" });
            _client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "0x1000" });

            SetLines(MainPath);
            Assert.That(_session.Breakpoints.Contains(0x1000), Is.True, "two lists still name it");
            _client.SetFunctionBreakpoints();
            Assert.That(_session.Breakpoints.Contains(0x1000), Is.True, "the address list still names it");
            _client.SetInstructionBreakpoints();
            Assert.That(_session.Breakpoints.Contains(0x1000), Is.False);
        }

        [Test]
        public void StackFrames_CarryFileAndLine()
        {
            ((ICallStackTracker)_session).OnCall(0x1009, 0x2000, 0x100C);
            _machine.MockCpu.CpuRegisters.PC = 0x200A;

            List<StackFrame> frames = _client.StackTrace().StackFrames;
            Assert.That(frames, Has.Count.EqualTo(2));
            Assert.That(frames[0].Source!.Path, Is.EqualTo("util.c"));
            Assert.That(frames[0].Line, Is.EqualTo(3));
            Assert.That(frames[1].Source!.Name, Is.EqualTo("main.c"));
            Assert.That(frames[1].Line, Is.EqualTo(11));
        }

        [Test]
        public void StackFrame_OutsideTheProgram_HasNoSource()
        {
            _machine.MockCpu.CpuRegisters.PC = 0x0100;
            Assert.That(_client.StackTrace().StackFrames[0].Source, Is.Null, "in front of the program");
            _machine.MockCpu.CpuRegisters.PC = 0x20000;
            Assert.That(_client.StackTrace().StackFrames[0].Source, Is.Null, "far behind the last function");
        }

        [Test]
        public void LoadedSources_AndLinesWithCode_ComeFromTheSymbols()
        {
            List<Source> sources = _client.LoadedSources().Sources;
            Assert.That(sources, Has.Count.EqualTo(2));
            Assert.That(sources[1].Path, Is.EqualTo("util.c"));

            DapResponse resp = _client.BreakpointLocations(new Source { Path = MainPath }, line: 10, endLine: 20);
            List<BreakpointLocation> lines = DapClient.DeserializeBody<BreakpointLocationsResponseBody>(resp).Breakpoints;
            Assert.That(lines, Has.Count.EqualTo(3));
            Assert.That(lines[0].Line, Is.EqualTo(10));
            Assert.That(lines[1].Line, Is.EqualTo(11));
            Assert.That(lines[2].Line, Is.EqualTo(14));
        }

        private void AssertStops(bool line, bool function, bool address)
        {
            Assert.That(_session.Breakpoints.Contains(0x1008), Is.EqualTo(line), "the source line");
            Assert.That(_session.Breakpoints.Contains(0x2000), Is.EqualTo(function), "the function");
            Assert.That(_session.Breakpoints.Contains(0x3000), Is.EqualTo(address), "the address");
        }

        private SetBreakpointsResponseBody SetLines(string path, params int[] lines)
        {
            SourceBreakpoint[] list = new SourceBreakpoint[lines.Length];
            for (int i = 0; i < lines.Length; i++) list[i] = new SourceBreakpoint { Line = lines[i] };
            return Set(path, list);
        }

        private SetBreakpointsResponseBody Set(string path, params SourceBreakpoint[] list)
        {
            DapResponse resp = _client.SendRequest(DapCommands.SetBreakpoints, new SetBreakpointsRequest
            {
                Source = new Source { Path = path },
                Breakpoints = new List<SourceBreakpoint>(list),
            });
            Assert.That(resp.Success, Is.True, resp.Message);
            return DapClient.DeserializeBody<SetBreakpointsResponseBody>(resp);
        }

        /// <summary>
        /// The text of a file the symbols name is given; any other file of the computer is not.
        /// </summary>
        [Test]
        public void Source_GivesTheTextOfAFileTheSymbolsName_AndNoOther()
        {
            string known = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "source-" + System.Guid.NewGuid().ToString("N") + ".c");
            string other = known + ".other";
            System.IO.File.WriteAllText(known, "int main() { return 0; }");
            System.IO.File.WriteAllText(other, "secret");
            try
            {
                _machine.MockCpu.SymbolProvider = new LineTable(new SymbolTableBuilder().Freeze(), known);

                Assert.That(_client.Source(new Source { Path = known }).Content, Is.EqualTo("int main() { return 0; }"));
                DapResponse refused = _client.SendRequest(DapCommands.Source, new SourceRequest { Source = new Source { Path = other } });
                Assert.That(refused.Success, Is.False);
                Assert.That(refused.Message, Does.Contain(other));
            }
            finally
            {
                System.IO.File.Delete(known);
                System.IO.File.Delete(other);
            }
        }

        /// <summary>
        /// A file the symbols name that is not there any more: the reason, not an empty page.
        /// </summary>
        [Test]
        public void Source_OfAFileThatIsGone_SaysSo()
        {
            DapResponse gone = _client.SendRequest(DapCommands.Source, new SourceRequest { Source = new Source { Path = "main.c" } });
            Assert.That(gone.Success, Is.False);
            Assert.That(gone.Message, Does.Contain("cannot be read"));
        }

        /// <summary>
        /// An editor that leaves takes the break points on its source lines with it, so the machine runs on. One set by
        /// address stays: it is the user's own. In a restart the same editor comes straight back, so all stay.
        /// </summary>
        /// <param name="restart">Whether the client leaves as the first half of a restart.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void Disconnect_TakesTheLinesOfTheEditorAway(bool restart)
        {
            SetLines(MainPath, 10, 11);
            SetLines(UtilPath, 3);
            _client.SendRequest(DapCommands.SetInstructionBreakpoints, new SetInstructionBreakpointsRequest
            {
                Breakpoints = new System.Collections.Generic.List<InstructionBreakpoint> { new InstructionBreakpoint { InstructionReference = "0x1000" } },
            });

            _client.SendRequest(DapCommands.Disconnect, new DisconnectRequest { Restart = restart });

            Assert.That(_session.Breakpoints.Contains(0x1000), Is.True, "set by address too");
            Assert.That(_session.Breakpoints.Contains(0x1008), Is.EqualTo(restart));
            Assert.That(_session.Breakpoints.Contains(0x2008), Is.EqualTo(restart));
        }

        [Test]
        public void ListOfBreakPoints_NamesTheSourceFile_OfOneSetOnALine()
        {
            SetLines(MainPath, 11);
            DapResponse list = _client.SendRequest(DapCommands.ListInstructionBreakpoints, new ListInstructionBreakpointsRequest());
            Breakpoint only = ((ListInstructionBreakpointsResponseBody)list.Body!).Breakpoints[0];
            Assert.That(only.Source?.Path, Is.EqualTo(MainPath));
            Assert.That(only.Line, Is.EqualTo(11));
        }

        private static SymbolEntry Function(string name, uint address)
        {
            return new SymbolEntry(name, address, 0u, SymbolKind.Function, SymbolAttributes.None, SymbolBinding.Global,
                SymbolVisibility.Default, default, null, null, null, 0, 0u);
        }

        // Symbols with lines, as a reader of debug information makes them.
        private sealed class LineTable : FrozenTableSymbolProviderBase
        {
            public LineTable(FrozenSymbolTable table, string mainPath = "main.c")
                : base(table, new SymbolModule[0], new[]
                {
                    new SourceFileEntry("main.c", mainPath, 0, "test"),
                    new SourceFileEntry("util.c", "util.c", 0, "test"),
                })
            {
            }

            public override string Name => "test";
        }
    }
}
