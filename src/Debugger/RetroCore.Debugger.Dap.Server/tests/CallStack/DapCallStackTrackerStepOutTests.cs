//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Server.CallStack;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.CallStack
{
    /// <summary>
    /// "Step out" needs to know where the current subroutine comes back to. The debugger's own
    /// call stack keeper remembers the return address the CPU reports with each call.
    /// </summary>
    [TestFixture]
    public class DapCallStackTrackerStepOutTests
    {
        [Test]
        public void NoCallTracked_ThereIsNoStepOutTarget()
        {
            DapCallStackTracker tracker = new DapCallStackTracker();

            Assert.That(tracker.GetStepOutTarget(), Is.Null);
        }

        [Test]
        public void AfterACall_TheTargetIsTheReturnAddressOfThatCall()
        {
            DapCallStackTracker tracker = new DapCallStackTracker();

            tracker.OnCall(callerPc: 0x0100, targetPc: 0x0400, returnPc: 0x0103);

            Assert.That(tracker.GetStepOutTarget(), Is.EqualTo(0x0103u));
        }

        [Test]
        public void NestedCalls_TheTargetIsTheInnermostReturn_AndGoesBackOutWithEachReturn()
        {
            DapCallStackTracker tracker = new DapCallStackTracker();
            tracker.OnCall(0x0100, 0x0400, 0x0103);
            tracker.OnCall(0x0410, 0x0800, 0x0413);

            Assert.That(tracker.GetStepOutTarget(), Is.EqualTo(0x0413u));

            tracker.OnReturn(0x0413);
            Assert.That(tracker.GetStepOutTarget(), Is.EqualTo(0x0103u));

            tracker.OnReturn(0x0103);
            Assert.That(tracker.GetStepOutTarget(), Is.Null);
        }

        [Test]
        public void CallsReportedWithTheirStackSlot_KeepTheirReturnAddressToo()
        {
            DapCallStackTracker tracker = new DapCallStackTracker();
            tracker.OnCallOnStack(0x0100, 0x0400, 0x0103, returnSlot: 0x7FFE);
            tracker.OnCallOnStack(0x0410, 0x0800, 0x0413, returnSlot: 0x7FFC);

            Assert.That(tracker.GetStepOutTarget(), Is.EqualTo(0x0413u));

            // The stack pointer moved above the inner return address: that subroutine is gone.
            tracker.OnReturnFromStack(0x0413, stackPointer: 0x7FFE);

            Assert.That(tracker.Depth, Is.EqualTo(1));
            Assert.That(tracker.GetStepOutTarget(), Is.EqualTo(0x0103u));
        }

        [Test]
        public void Clear_ForgetsTheTarget()
        {
            DapCallStackTracker tracker = new DapCallStackTracker();
            tracker.OnCall(0x0100, 0x0400, 0x0103);

            tracker.Clear();

            Assert.That(tracker.GetStepOutTarget(), Is.Null);
        }

        [Test]
        public void StepOutRequest_AfterTheCpuReportedACall_WaitsAtTheReturnAddress()
        {
            MockMachine machine = MockMachine.Create();
            using DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            using InProcessTransport transport = new InProcessTransport(session);
            using DapClient client = new DapClient(transport);
            transport.Open();
            machine.MockCpu.CallStack!.OnCall(0x0100, 0x0400, 0x0103);
            Assert.That(session.ShouldBreak(0x0103), Is.False, "no break point there before the request");

            client.StepOut(threadId: 1);

            Assert.That(session.ShouldBreak(0x0103), Is.False, "the subroutine has not returned");
            machine.MockCpu.CallStack!.OnReturn(0x0103);
            Assert.That(session.ShouldBreak(0x0103), Is.True, "a one-time break point stands at the return address");
        }
    }
}
