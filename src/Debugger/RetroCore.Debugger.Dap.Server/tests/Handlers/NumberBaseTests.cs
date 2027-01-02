//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;

namespace RetroCore.Debugger.Dap.Server.Tests.Handlers
{
    /// <summary>Numbers typed in three bases, and the switch for the base that values are shown in.</summary>
    [TestFixture]
    public class NumberBaseTests
    {
        private MockMachine _machine = null!;
        private DapDebugSession _session = null!;

        [SetUp]
        public void Setup()
        {
            _machine = MockMachine.Create();
            _machine.MockCpu.CpuRegisters.A = 0x42;
            _session = new DapDebugSession();
            _session.Attach(_machine);
        }

        [TearDown]
        public void Teardown() => _session.Dispose();

        [TestCase("0x42")]
        [TestCase("102B")]
        [TestCase("0102")]
        [TestCase("D66")]
        [TestCase("66D")]
        [TestCase("66")]
        public void Evaluate_ReadsEachForm(string typed)
        {
            Assert.That(Evaluate(typed), Is.EqualTo("0x42"));
            Assert.That(Evaluate("A == " + typed), Is.EqualTo("0x1"));
        }

        [TestCase("octal", "102B")]
        [TestCase("decimal", "66")]
        [TestCase("hex", "0x42")]
        public void SetRadix_ChangesWhatIsShown(string radix, string expected)
        {
            Assert.That(Send(DapCommands.SetRadix, new SetRadixRequest { Radix = radix }).Success, Is.True);

            Assert.That(Evaluate("A"), Is.EqualTo(expected));
            Assert.That(Evaluate("A + 0"), Is.EqualTo(expected));
            Assert.That(Evaluate("A", hex: true), Is.EqualTo("0x42"), "a request that asks for hex gets hex");
        }

        [Test]
        public void SetRadix_WithAnotherWord_IsRefused_AndChangesNothing()
        {
            DapResponse answer = Send(DapCommands.SetRadix, new SetRadixRequest { Radix = "roman" });

            Assert.That(answer.Success, Is.False);
            Assert.That(answer.Message, Is.EqualTo("radix is octal, decimal or hex, not 'roman'"));
            Assert.That(Evaluate("A"), Is.EqualTo("0x42"));
        }

        [Test]
        public void ConsoleCommandRadix_SwitchesAndTells()
        {
            Assert.That(Evaluate("radix"), Is.EqualTo("radix hex"));
            Assert.That(Evaluate("radix Octal"), Is.EqualTo("radix octal"));
            Assert.That(Evaluate("A"), Is.EqualTo("102B"));
        }

        [Test]
        public void Attach_WithRadix_ShowsValuesInThatBase()
        {
            Assert.That(Send(DapCommands.Attach, new AttachRequest { Radix = "decimal" }).Success, Is.True);

            Assert.That(Evaluate("A"), Is.EqualTo("66"));
        }

        [TestCase("0100", 64u)]
        [TestCase("100", 100u)]
        [TestCase("phys:100B", 64u)]
        [TestCase("D:D100@3", 100u)]
        [TestCase("D:100D@3", 100u)]
        public void MemoryReference_ReadsEachForm(string text, uint expected)
        {
            Assert.That(DapDebugSession.TryParseMemoryReference(text, out uint address, out _, out _), Is.True);
            Assert.That(address, Is.EqualTo(expected));
        }

        private DapResponse Send(string command, object arguments)
            => _session.SendRequest(new DapRequest { Command = command, Arguments = arguments });

        private string Evaluate(string expression, bool hex = false)
        {
            DapResponse answer = Send(DapCommands.Evaluate, new EvaluateRequest
            {
                Expression = expression,
                Context = DapEvaluationContext.Repl,
                Format = hex ? new ValueFormat { Hex = true } : null,
            });
            Assert.That(answer.Success, Is.True, answer.Message);
            return ((EvaluateResponseBody)answer.Body!).Result;
        }
    }
}
