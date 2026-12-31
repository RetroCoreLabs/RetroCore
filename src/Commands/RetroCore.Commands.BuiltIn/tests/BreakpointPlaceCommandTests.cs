//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Common;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary>
    /// The address space, the processor and the program in <c>break.set</c>, <c>watch.set</c>, the clear commands and the
    /// lists.
    /// </summary>
    [TestFixture]
    public sealed class BreakpointPlaceCommandTests
    {
        private FakeDapSink _sink = null!;
        private RecordingContext _context = null!;
        private CommandDispatcher _dispatcher = null!;

        [SetUp]
        public void SetUp()
        {
            _sink = new FakeDapSink();
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new DebugCommandModule(_sink));
            _dispatcher = new CommandDispatcher(registry);
            _context = new RecordingContext();
            registry.BindContext(_context);
        }

        private void ListIs(params Breakpoint[] lines)
        {
            _sink.Handlers[DapCommands.ListInstructionBreakpoints] = _ => new DapResponse
            {
                Success = true,
                Body = new ListInstructionBreakpointsResponseBody { Breakpoints = new List<Breakpoint>(lines) },
            };
        }

        private static Breakpoint Line(int id, string reference, string? processor = null) => new Breakpoint
        {
            Id = id,
            Verified = true,
            InstructionReference = reference,
            Processor = processor,
            InstructionBreakpoint = new InstructionBreakpoint { InstructionReference = reference },
        };

        private List<InstructionBreakpoint> Sent()
        {
            DapRequest? request = _sink.FirstFor(DapCommands.SetInstructionBreakpoints);
            Assert.That(request, Is.Not.Null, "nothing was sent");
            return ((SetInstructionBreakpointsRequest)request!.Arguments!).Breakpoints!;
        }

        /// <summary>
        /// What is typed goes out in the one form, with hexadecimal numbers.
        /// </summary>
        /// <param name="line">
        /// The command.
        /// </param>
        /// <param name="sent">
        /// The address in the request.
        /// </param>
        [TestCase("break.set phys:0x5000", "phys:0x5000")]
        [TestCase("break.set P:0x5000", "phys:0x5000")]
        [TestCase("break.set z80/0x1300", "z80/0x1300")]
        [TestCase("break.set 0x1300 --processor=z80", "z80/0x1300")]
        [TestCase("break.set 0x2000 --program=3", "0x2000#0x3")]
        [TestCase("break.set \"0x2000#context:3\"", "0x2000#context:0x3")]
        [TestCase("break.set 0x2000 --program=context:3", "0x2000#context:0x3")]
        [TestCase("break.set drive8/phys:0xEB00@2 --program=ring:1", "drive8/phys:0xEB00@2#ring:0x1")]
        public void BreakSet_SendsTheWholeAddress(string line, string sent)
        {
            ListIs();
            _dispatcher.InvokeText(line, _context);
            Assert.That(Sent(), Has.Count.EqualTo(1));
            Assert.That(Sent()[0].InstructionReference, Is.EqualTo(sent));
        }

        /// <summary>
        /// The address is read in the radix numbers are typed in, and always sent in hexadecimal.
        /// </summary>
        [Test]
        public void BreakSet_ReadsTheAddressInTheChosenRadix()
        {
            Numeric.NumericPresentation before = Numeric.currentNumericPresentation;
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            try
            {
                ListIs();
                _dispatcher.InvokeText("break.set phys:1000@3", _context);
                Assert.That(Sent()[0].InstructionReference, Is.EqualTo("phys:0x200@3"));
            }
            finally
            {
                Numeric.currentNumericPresentation = before;
            }
        }

        [TestCase("break.set z80/0x1300 --processor=8502")]
        [TestCase("break.set \"0x1300#1\" --program=2")]
        [TestCase("break.set z80/")]
        public void BreakSet_WithPartsThatSpeakAgainstEachOther_SendsNothing(string line)
        {
            ListIs();
            _dispatcher.InvokeText(line, _context);
            Assert.That(_sink.CountFor(DapCommands.SetInstructionBreakpoints), Is.Zero);
        }

        /// <summary>
        /// The others stay as they were sent, and the same number in another space is another break point.
        /// </summary>
        [Test]
        public void BreakSet_KeepsTheOthersAsTheyAre()
        {
            ListIs(Line(1, "phys:0x5000"), Line(2, "0x5000#context:3"));
            _dispatcher.InvokeText("break.set 0x5000", _context);
            List<InstructionBreakpoint> sent = Sent();
            Assert.That(sent, Has.Count.EqualTo(3));
            Assert.That(sent[0].InstructionReference, Is.EqualTo("phys:0x5000"));
            Assert.That(sent[1].InstructionReference, Is.EqualTo("0x5000#context:3"));
            Assert.That(sent[2].InstructionReference, Is.EqualTo("0x5000"));
        }

        /// <summary>
        /// A plain address clears every break point there, a bound one only its own.
        /// </summary>
        /// <param name="address">
        /// What is typed.
        /// </param>
        /// <param name="left">
        /// How many stay.
        /// </param>
        [TestCase("0x5000", 1)]
        [TestCase("phys:0x5000", 3)]
        [TestCase("0x5000 --program=context:3", 3)]
        [TestCase("0x5000 --program=context:4", 4)]
        [TestCase("0x6000", 3)]
        public void BreakClear_MatchesEveryPartThatIsTyped(string address, int left)
        {
            ListIs(Line(1, "0x5000"), Line(2, "phys:0x5000"), Line(3, "0x5000#context:3"), Line(4, "0x6000"));
            _dispatcher.InvokeText("break.clear --addr=" + address, _context);
            Assert.That(left == 4 ? 4 : Sent().Count, Is.EqualTo(left));
            Assert.That(_sink.CountFor(DapCommands.SetInstructionBreakpoints), Is.EqualTo(left == 4 ? 0 : 1), "nothing found, nothing sent");
        }

        /// <summary>
        /// A processor or a program without an address must not clear everything.
        /// </summary>
        /// <param name="line">
        /// The command.
        /// </param>
        [TestCase("break.clear --processor=z80")]
        [TestCase("break.clear --program=3")]
        [TestCase("watch.clear --processor=z80")]
        public void Clear_WithoutAnAddress_ForOneProcessor_IsRefused(string line)
        {
            ListIs(Line(1, "0x5000"));
            _dispatcher.InvokeText(line, _context);
            Assert.That(_sink.CountFor(DapCommands.SetInstructionBreakpoints), Is.Zero);
            Assert.That(_sink.CountFor(DapCommands.SetDataBreakpoints), Is.Zero);
        }

        [Test]
        public void BreakList_SaysWhatEachIsBoundTo()
        {
            Breakpoint line = Line(1, "z80/phys:0x5000@2#context:3", "z80");
            line.AddressSpace = DapDataAddressSpace.Physical;
            line.Pil = 2;
            line.Program = "context:3";
            ListIs(line);
            _dispatcher.InvokeText("break.list", _context);
            Assert.That(_context.Sink.Tables[0].Cell(0, 2), Is.EqualTo("physical, z80, level 2, context:3"));
        }

        [TestCase("watch.set 0x1500 --processor=z80 --program=3", "z80/0x1500#0x3")]
        [TestCase("watch.set z80/phys:0x1500", "z80/phys:0x1500")]
        [TestCase("watch.set 0x1500@5", "0x1500@5")]
        public void WatchSet_SendsTheWholeAddress(string line, string sent)
        {
            _dispatcher.InvokeText(line, _context);
            DapRequest? request = _sink.FirstFor(DapCommands.SetDataBreakpoints);
            Assert.That(request, Is.Not.Null);
            Assert.That(((SetDataBreakpointsRequest)request!.Arguments!).Breakpoints![0].DataId, Is.EqualTo(sent));
        }
    }
}
