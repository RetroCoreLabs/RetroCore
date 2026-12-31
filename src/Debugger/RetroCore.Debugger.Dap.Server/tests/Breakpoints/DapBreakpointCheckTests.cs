//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server.Breakpoints;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Breakpoints
{
    /// <summary>
    /// A break point with a condition stops only when the condition holds; one with a hit
    /// count only on the times the rule names. Both are asked each time the CPU reaches the
    /// address.
    /// </summary>
    [TestFixture]
    public class DapBreakpointCheckTests
    {
        private MockMachine _machine = null!;
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = MockMachine.Create();
            _session = new DapDebugSession();
            _session.Attach(_machine);
            _transport = new InProcessTransport(_session);
            _client = new DapClient(_transport);
            _transport.Open();
        }

        [TearDown]
        public void TearDown()
        {
            _client.Dispose();
            _transport.Dispose();
            _session.Dispose();
        }

        private Breakpoint SetOne(string? condition, string? hitCondition)
        {
            SetBreakpointsResponseBody body = _client.SetInstructionBreakpoints(
                new InstructionBreakpoint { InstructionReference = "0x100", Condition = condition, HitCondition = hitCondition });
            Assert.That(body.Breakpoints, Has.Count.EqualTo(1));
            return body.Breakpoints[0];
        }

        /// <summary>Asks the session ten times and writes down which times it said "stop".</summary>
        private string TenArrivals()
        {
            char[] answers = new char[10];
            for (int i = 0; i < 10; i++)
            {
                answers[i] = _session.ShouldBreak(0x100) ? 'S' : '-';
            }
            return new string(answers);
        }

        [Test]
        public void NoConditionAndNoHitCount_StopsEveryTime()
        {
            Assert.That(SetOne(null, null).Verified, Is.True);

            Assert.That(TenArrivals(), Is.EqualTo("SSSSSSSSSS"));
        }

        [Test]
        public void ACondition_StopsOnlyWhileItHolds()
        {
            Assert.That(SetOne("A == 8", null).Verified, Is.True);

            _machine.MockCpu.CpuRegisters.A = 7;
            Assert.That(_session.ShouldBreak(0x100), Is.False);
            _machine.MockCpu.CpuRegisters.A = 8;
            Assert.That(_session.ShouldBreak(0x100), Is.True);
            _machine.MockCpu.CpuRegisters.A = 9;
            Assert.That(_session.ShouldBreak(0x100), Is.False);
        }

        [Test]
        public void ACondition_MayReadMemory()
        {
            Assert.That(SetOne("[0x2000] == 0x5A && SP > 0x1000", null).Verified, Is.True);
            _machine.MockCpu.CpuRegisters.SP = 0x2000;

            Assert.That(_session.ShouldBreak(0x100), Is.False);
            _machine.Bus.WriteMemory(0x2000, 0x5A);
            Assert.That(_session.ShouldBreak(0x100), Is.True);
        }

        [Test]
        public void AnotherAddress_IsNotTouchedByTheCondition()
        {
            SetOne("A == 8", null);
            _machine.MockCpu.CpuRegisters.A = 8;

            Assert.That(_session.ShouldBreak(0x101), Is.False);
        }

        [TestCase("3", "--SSSSSSSS")]
        [TestCase(">=3", "--SSSSSSSS")]
        [TestCase("==3", "--S-------")]
        [TestCase("=3", "--S-------")]
        [TestCase(">3", "---SSSSSSS")]
        [TestCase("<3", "SS--------")]
        [TestCase("<=3", "SSS-------")]
        [TestCase("%3", "--S--S--S-")]
        [TestCase(" >= 3 ", "--SSSSSSSS")]
        [TestCase("1", "SSSSSSSSSS")]
        public void AHitCount_StopsOnTheTimesTheRuleNames(string hitCondition, string expected)
        {
            Assert.That(SetOne(null, hitCondition).Verified, Is.True);

            Assert.That(TenArrivals(), Is.EqualTo(expected));
        }

        [Test]
        public void WithBoth_OnlyTimesTheConditionHoldsAreCounted()
        {
            Assert.That(SetOne("A == 8", "==2").Verified, Is.True);

            _machine.MockCpu.CpuRegisters.A = 8;
            Assert.That(_session.ShouldBreak(0x100), Is.False, "first time it holds");
            _machine.MockCpu.CpuRegisters.A = 1;
            Assert.That(_session.ShouldBreak(0x100), Is.False, "does not hold: not counted");
            Assert.That(_session.ShouldBreak(0x100), Is.False, "does not hold: not counted");
            _machine.MockCpu.CpuRegisters.A = 8;
            Assert.That(_session.ShouldBreak(0x100), Is.True, "second time it holds");
            Assert.That(_session.ShouldBreak(0x100), Is.False, "third time it holds");
        }

        [Test]
        public void SettingTheBreakPointAgainUnchanged_KeepsTheCount()
        {
            SetOne(null, "==2");
            Assert.That(_session.ShouldBreak(0x100), Is.False);

            SetOne(null, "==2");

            Assert.That(_session.ShouldBreak(0x100), Is.True, "the second arrival, although the list was sent again in between");
        }

        [Test]
        public void SettingTheBreakPointAgainWithAnotherRule_StartsTheCountAgain()
        {
            SetOne(null, ">=2");
            Assert.That(_session.ShouldBreak(0x100), Is.False);

            SetOne(null, "==2");

            Assert.That(_session.ShouldBreak(0x100), Is.False, "the first arrival after setting it again");
            Assert.That(_session.ShouldBreak(0x100), Is.True);
        }

        [TestCase("A ==")]
        [TestCase("A $ 1")]
        [TestCase("(A == 1")]
        public void AConditionThatCannotBeRead_IsRefused_AndNoBreakPointIsSet(string condition)
        {
            Breakpoint answer = SetOne(condition, null);

            Assert.That(answer.Verified, Is.False);
            Assert.That(answer.Message, Does.StartWith("Bad condition"));
            Assert.That(_session.Breakpoints.Contains(0x100), Is.False);
        }

        [Test]
        public void AConditionNamingARegisterTheCpuDoesNotHave_IsRefused()
        {
            Breakpoint answer = SetOne("NOSUCH == 1", null);

            Assert.That(answer.Verified, Is.False);
            Assert.That(answer.Message, Does.Contain("NOSUCH"));
            Assert.That(_session.Breakpoints.Contains(0x100), Is.False);
        }

        [TestCase("abc")]
        [TestCase("0")]
        [TestCase("-1")]
        [TestCase(">=")]
        [TestCase("3.5")]
        public void AHitCountThatCannotBeRead_IsRefused(string hitCondition)
        {
            Breakpoint answer = SetOne(null, hitCondition);

            Assert.That(answer.Verified, Is.False);
            Assert.That(answer.Message, Does.StartWith("Bad hit count"));
            Assert.That(_session.Breakpoints.Contains(0x100), Is.False);
        }

        [Test]
        public void AConditionThatCannotBeWorkedOutWhenReached_Stops_AndTheCheckSaysWhy()
        {
            Assert.That(SetOne("10 / A == 2", null).Verified, Is.True);
            _machine.MockCpu.CpuRegisters.A = 0;

            Assert.That(_session.ShouldBreak(0x100), Is.True);

            Assert.That(_session.Breakpoints.TryGetCheck(0x100, out DapBreakpointCheck? check), Is.True);
            Assert.That(check!.LastProblem, Does.Contain("Division by zero"));
        }

        [Test]
        public void ABreakPointSetWithoutCondition_ReplacesOneWithACondition()
        {
            SetOne("A == 8", null);
            _machine.MockCpu.CpuRegisters.A = 1;
            Assert.That(_session.ShouldBreak(0x100), Is.False);

            SetOne(null, null);

            Assert.That(_session.ShouldBreak(0x100), Is.True);
        }

        [Test]
        public void AOneTimeBreakPointOfStepOut_AtTheSameAddress_StopsWhateverTheCondition()
        {
            SetOne("A == 8", null);
            _machine.MockCpu.CpuRegisters.A = 1;
            _machine.MockCpu.CallStack!.OnCall(0x0080, 0x0400, 0x0100);

            _client.StepOut(threadId: 1);
            _machine.MockCpu.CallStack!.OnReturn(0x0100);

            Assert.That(_session.ShouldBreak(0x100), Is.True);

            // Used up, the user's break point and its condition are still there.
            Assert.That(_session.Breakpoints.ConsumeOneShot(0x100), Is.True);
            Assert.That(_session.Breakpoints.Contains(0x100), Is.True);
            Assert.That(_session.ShouldBreak(0x100), Is.False, "A is 1, the condition asks for 8");
        }

        [Test]
        public void WhenTheCpuStopsAtTheStepOutsAddress_TheOneTimeStopIsUsedUp()
        {
            _machine.MockCpu.CallStack!.OnCall(0x0080, 0x0400, 0x0300);
            _client.StepOut(threadId: 1);
            _machine.MockCpu.CallStack!.OnReturn(0x0300);
            Assert.That(_session.ShouldBreak(0x300), Is.True);

            // The CPU reaches the address and stops in front of the instruction there.
            _machine.MockCpu.SetBreakpointAddress(0x300);
            _machine.MockCpu.TriggerStop(RetroCore.CPU.Base.StopMode.PAUSED, "breakpoint at $0300");

            Assert.That(_session.ShouldBreak(0x300), Is.False, "the next arrival there runs on");
        }

        [Test]
        public void WhenTheCpuStopsSomewhereElseFirst_TheStepIsOver_AndItsStopIsGone()
        {
            SetOne(null, null);
            _machine.MockCpu.CallStack!.OnCall(0x0080, 0x0400, 0x0300);
            _client.StepOut(threadId: 1);

            // The user's break point at 0x100 is reached before the subroutine comes back.
            _machine.MockCpu.SetBreakpointAddress(0x100);
            _machine.MockCpu.TriggerStop(RetroCore.CPU.Base.StopMode.PAUSED, "breakpoint at $0100");

            Assert.That(_session.ShouldBreak(0x300), Is.False, "the step out ended at the other stop");
            Assert.That(_session.ShouldBreak(0x100), Is.True, "the user's break point stays");
        }

        [Test]
        public void SettingBreakPointsWhileAStepOutIsUnderWay_KeepsTheStepOutsStop()
        {
            _machine.MockCpu.CallStack!.OnCall(0x0080, 0x0400, 0x0300);
            _client.StepOut(threadId: 1);
            _machine.MockCpu.CallStack!.OnReturn(0x0300);
            Assert.That(_session.ShouldBreak(0x300), Is.True);

            SetOne(null, null);

            Assert.That(_session.ShouldBreak(0x300), Is.True, "the step out still has its stop");
            Assert.That(_session.ShouldBreak(0x100), Is.True);
        }
    }
}
