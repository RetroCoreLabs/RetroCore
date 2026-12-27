//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Lifecycle
{
    /// <summary>
    /// Attach / Detach symmetry and invariants — 100x round-trip assertion that
    /// no event subscribers leak, that double-attach is rejected, and that
    /// Dispose detaches transparently.
    /// </summary>
    [TestFixture]
    public class AttachDetachTests
    {
        [Test]
        public void Attach_ThenDetach_ClearsMachineDebugger()
        {
            MockMachine m = MockMachine.Create();
            DapDebugSession s = new DapDebugSession();
            s.Attach(m);
            Assert.That(m.Debugger, Is.SameAs(s));
            s.Detach();
            Assert.That(m.Debugger, Is.Null);
            s.Dispose();
        }

        [Test]
        public void Attach_WiresCpuDebugger()
        {
            MockMachine m = MockMachine.Create();
            DapDebugSession s = new DapDebugSession();
            s.Attach(m);
            Assert.That(m.Cpu.Debugger, Is.SameAs(s));
            s.Dispose();
        }

        [Test]
        public void Attach_DoesNotBindTracer_UntilTracingEnabled()
        {
            MockMachine m = MockMachine.Create();
            DapDebugSession s = new DapDebugSession();
            s.Attach(m);
            // The session is no longer the CPU's tracer. The shared
            // GenericDisassemblyTracer is bound on demand when the client enables
            // tracing via setCpuTracing, so the hot path stays free until then.
            Assert.That(m.Cpu.Tracer, Is.Null);
            s.Dispose();
        }

        [Test]
        public void MachineReplacesBusAndCpu_SessionFollowsToTheNewCpu_AndLetsGoOfTheOldOne()
        {
            MockMachine m = MockMachine.Create();
            DapDebugSession s = new DapDebugSession();
            s.Attach(m);
            MockCpu oldCpu = m.MockCpu;

            m.ReplaceWithFreshBusAndCpu();

            Assert.That(m.MockCpu, Is.Not.SameAs(oldCpu));
            Assert.That(s.DebugCpu, Is.SameAs(m.MockCpu), "The session looks at the new CPU.");
            Assert.That(m.Debugger, Is.SameAs(s));
            Assert.That(m.MockCpu.Debugger, Is.SameAs(s));
            Assert.That(m.MockCpu.CallStack, Is.SameAs(s));
            Assert.That(oldCpu.Debugger, Is.Null, "The old CPU is let go of.");
            Assert.That(oldCpu.CallStack, Is.Null);

            s.Detach();
            Assert.That(m.MockCpu.Debugger, Is.Null, "Detach unhooks the new CPU.");
            Assert.That(m.Debugger, Is.Null);
            s.Dispose();
        }

        [Test]
        public void MachineReplacesBusAndCpu_AfterDetach_SessionIsNotTouched()
        {
            MockMachine m = MockMachine.Create();
            DapDebugSession s = new DapDebugSession();
            s.Attach(m);
            s.Detach();

            m.ReplaceWithFreshBusAndCpu();

            Assert.That(s.DebugCpu, Is.Null);
            Assert.That(m.MockCpu.Debugger, Is.Null);
            s.Dispose();
        }

        [Test]
        public void Attach_WhenAlreadyAttached_Throws()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            s.Attach(m);
            Assert.That(() => s.Attach(m), Throws.InstanceOf<InvalidOperationException>());
        }

        [Test]
        public void Detach_WhenNotAttached_IsNoOp()
        {
            DapDebugSession s = new DapDebugSession();
            Assert.DoesNotThrow(() => s.Detach());
            s.Dispose();
        }

        [Test]
        public void Dispose_WhenAttached_DetachesAutomatically()
        {
            MockMachine m = MockMachine.Create();
            DapDebugSession s = new DapDebugSession();
            s.Attach(m);
            s.Dispose();
            Assert.That(m.Debugger, Is.Null);
            Assert.That(m.Cpu.Debugger, Is.Null);
        }

        [Test]
        public void AttachDetach_100Times_LeavesNoResidualState()
        {
            MockMachine m = MockMachine.Create();
            for (int i = 0; i < 100; i++)
            {
                DapDebugSession s = new DapDebugSession();
                s.Attach(m);
                Assert.That(m.Debugger, Is.Not.Null, "iteration " + i);
                s.Detach();
                Assert.That(m.Debugger, Is.Null, "iteration " + i);
                s.Dispose();
            }
        }

        [Test]
        public void Attach_IsAttachedReflectsState()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            Assert.That(s.IsAttached, Is.False);
            s.Attach(m);
            Assert.That(s.IsAttached, Is.True);
            s.Detach();
            Assert.That(s.IsAttached, Is.False);
        }

        [Test]
        public void Machine_Property_ReflectsAttachedMachine()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            Assert.That(s.Machine, Is.Null);
            s.Attach(m);
            Assert.That(s.Machine, Is.SameAs(m));
            s.Detach();
            Assert.That(s.Machine, Is.Null);
        }

        [Test]
        public void ReattachAfterDetach_Succeeds()
        {
            MockMachine m1 = MockMachine.Create();
            MockMachine m2 = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            s.Attach(m1);
            s.Detach();
            s.Attach(m2);
            Assert.That(s.Machine, Is.SameAs(m2));
        }
    }
}
