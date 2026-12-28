//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server.Breakpoints;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Breakpoints
{
    /// <summary>
    /// A break point with a log message writes a line to the client and lets the machine run
    /// on. Parts in curly brackets are worked out in the language of break point conditions.
    /// </summary>
    [TestFixture]
    public class DapLogMessageTests
    {
        private sealed class Values : IConditionValues
        {
            public bool TryGetRegister(string name, out long value)
            {
                value = name == "A" ? 0x42 : name == "N" ? -5 : 0;
                return name == "A" || name == "N";
            }

            public bool TryReadMemory(long address, out long value)
            {
                value = address == 0x700 ? 0x1234 : 0;
                return address == 0x700;
            }
        }

        private static string Line(string text)
        {
            Assert.That(DapLogMessage.TryParse(text, out DapLogMessage? message, out string error), Is.True, error);
            return message!.Format(new Values());
        }

        // ── the text ─────────────────────────────────────────────

        [Test]
        public void TextWithoutBrackets_IsWrittenAsItIs()
        {
            Assert.That(Line("reached the loop"), Is.EqualTo("reached the loop"));
        }

        [Test]
        public void PartsInBrackets_AreReplacedByTheirValues()
        {
            Assert.That(Line("A={A} next={A + 1} word={[0x700]}!"), Is.EqualTo("A=0x42 next=0x43 word=0x1234!"));
        }

        [Test]
        public void ANegativeValue_IsWrittenAsATenBasedNumber()
        {
            Assert.That(Line("{N}"), Is.EqualTo("-5"));
        }

        [Test]
        public void AClosingBracketOnItsOwn_IsOrdinaryText()
        {
            Assert.That(Line("a } b"), Is.EqualTo("a } b"));
        }

        [Test]
        public void APartThatCannotBeWorkedOut_IsWrittenWithTheReason_AndTheRestAsUsual()
        {
            string line = Line("x={A / 0} A={A}");

            Assert.That(line, Does.StartWith("x={A / 0: "));
            Assert.That(line, Does.Contain("Division by zero"));
            Assert.That(line, Does.EndWith("} A=0x42"));
        }

        [TestCase("open { here", "has no '}'")]
        [TestCase("empty {} here", "empty brackets")]
        [TestCase("bad {A +} here", "{A +}")]
        public void ATextThatCannotBeRead_IsRefused_WithTheReason(string text, string expected)
        {
            Assert.That(DapLogMessage.TryParse(text, out _, out string error), Is.False);
            Assert.That(error, Does.Contain(expected));
        }

        // ── through a session ────────────────────────────────────

        private MockMachine _machine = null!;
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;
        private readonly List<string> _lines = new List<string>();
        private int _stops;

        [SetUp]
        public void SetUp()
        {
            _lines.Clear();
            _stops = 0;
            _machine = MockMachine.Create();
            _session = new DapDebugSession();
            _session.Attach(_machine);
            _transport = new InProcessTransport(_session);
            _client = new DapClient(_transport);
            _client.Output += body => { lock (_lines) _lines.Add(body.Output ?? ""); };
            _client.Stopped += body => _stops++;
            _transport.Open();
        }

        [TearDown]
        public void TearDown()
        {
            _client.Dispose();
            _transport.Dispose();
            _session.Dispose();
        }

        private string[] Lines { get { lock (_lines) return _lines.ToArray(); } }

        private Breakpoint SetLogPoint(string logMessage, string? condition = null, string? hitCondition = null)
        {
            SetBreakpointsResponseBody body = _client.SetInstructionBreakpoints(new InstructionBreakpoint
            {
                InstructionReference = "0x1000",
                Condition = condition,
                HitCondition = hitCondition,
                LogMessage = logMessage,
            });
            return body.Breakpoints[0];
        }

        [Test]
        public void OnAnInstruction_TheLineIsWritten_AndTheMachineIsNotStopped()
        {
            Assert.That(SetLogPoint("at {PC}: A={A}").Verified, Is.True);
            _machine.MockCpu.CpuRegisters.PC = 0x1000;
            _machine.MockCpu.CpuRegisters.A = 7;

            Assert.That(_session.ShouldBreak(0x1000), Is.False);

            Assert.That(Lines, Is.EqualTo(new[] { "at 0x1000: A=0x7\n" }));
        }

        [Test]
        public void WithACondition_TheLineIsWrittenOnlyWhileItHolds()
        {
            SetLogPoint("A is {A}", condition: "A == 8");

            _machine.MockCpu.CpuRegisters.A = 7;
            Assert.That(_session.ShouldBreak(0x1000), Is.False);
            _machine.MockCpu.CpuRegisters.A = 8;
            Assert.That(_session.ShouldBreak(0x1000), Is.False);

            Assert.That(Lines, Is.EqualTo(new[] { "A is 0x8\n" }));
        }

        [Test]
        public void WithAHitCount_TheLineIsWrittenOnTheTimesTheRuleNames()
        {
            SetLogPoint("again", hitCondition: "%2");

            for (int i = 0; i < 5; i++) _session.ShouldBreak(0x1000);

            Assert.That(Lines, Has.Length.EqualTo(2));
        }

        [Test]
        public void AConditionThatCannotBeWorkedOut_StopsAllTheSame()
        {
            SetLogPoint("never mind", condition: "10 / A == 1");
            _machine.MockCpu.CpuRegisters.A = 0;

            Assert.That(_session.ShouldBreak(0x1000), Is.True);
            Assert.That(Lines, Is.Empty);
        }

        [Test]
        public void ATextThatCannotBeRead_IsRefusedWhenTheBreakPointIsSet()
        {
            Breakpoint answer = SetLogPoint("A={A");

            Assert.That(answer.Verified, Is.False);
            Assert.That(answer.Message, Does.StartWith("Bad log message"));
            Assert.That(_session.ShouldBreak(0x1000), Is.False, "no break point was set");
        }

        [Test]
        public void ARegisterTheCpuDoesNotHave_IsRefusedWhenTheBreakPointIsSet()
        {
            Breakpoint answer = SetLogPoint("{NOSUCH}");

            Assert.That(answer.Verified, Is.False);
            Assert.That(answer.Message, Does.Contain("NOSUCH"));
        }

        [Test]
        public void OnMemory_TheLineNamesTheAccess_AndIsWrittenOncePerInstruction()
        {
            SetBreakpointsResponseBody body = _client.SetDataBreakpoints(new DataBreakpoint
            {
                DataId = "phys:0x2000",
                AccessType = DapDataAccessType.Write,
                AddressSpace = DapDataAddressSpace.Physical,
                LogMessage = "write of {VALUE} to {ADDRESS}",
            });
            Assert.That(body.Breakpoints[0].Verified, Is.True, body.Breakpoints[0].Message);
            IWatchpointManager bus = _session;

            _machine.MockCpu.TriggerAccount(4);
            bus.OnPhysicalMemoryAccessed(0x2000, 0, 0x5A, true, "test", MemoryAccessType.Write);
            bus.OnPhysicalMemoryAccessed(0x2000, 0, 0x5A, true, "test", MemoryAccessType.Write);
            _machine.MockCpu.TriggerAccount(4);
            bus.OnPhysicalMemoryAccessed(0x2000, 0, 0x5B, true, "test", MemoryAccessType.Write);

            Assert.That(Lines, Is.EqualTo(new[] { "write of 0x5A to 0x2000\n", "write of 0x5B to 0x2000\n" }));
            Assert.That(_stops, Is.EqualTo(0));
            Assert.That(_machine.MockCpu.StopMode, Is.EqualTo(StopMode.NONE));
        }
    }
}
