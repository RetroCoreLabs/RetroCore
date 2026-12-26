//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Input;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests
{
    [TestFixture]
    public sealed class MachineInputHelperTests
    {
        private sealed class MatrixFake : IInputMachine, IMatrixKeyboardMachine
        {
            public readonly List<char> Queued = new List<char>();
            public readonly List<char> Latched = new List<char>();
            public void QueueChar(char c) => Queued.Add(c);
            public void TextInput(char c) => Latched.Add(c);
            public void KeyDown(HostKey key) { }
            public void KeyUp(HostKey key) { }
        }

        private sealed class LatchFake : IInputMachine
        {
            public readonly List<char> Latched = new List<char>();
            public void TextInput(char c) => Latched.Add(c);
            public void KeyDown(HostKey key) { }
            public void KeyUp(HostKey key) { }
        }

        private sealed class NotInput
        {
            // No interfaces — should be ignored.
        }

        // ----- InjectLive -----

        [Test]
        public void InjectLive_Matrix_Routes_To_QueueChar()
        {
            MatrixFake m = new MatrixFake();
            bool ok = MachineInputHelper.InjectLive(m, 'A');

            Assert.That(ok, Is.True);
            Assert.That(m.Queued, Is.EqualTo(new[] { 'A' }));
            Assert.That(m.Latched, Is.Empty);
        }

        [Test]
        public void InjectLive_Latch_Routes_To_TextInput()
        {
            LatchFake m = new LatchFake();
            bool ok = MachineInputHelper.InjectLive(m, 'A');

            Assert.That(ok, Is.True);
            Assert.That(m.Latched, Is.EqualTo(new[] { 'A' }));
        }

        [Test]
        public void InjectLive_NotInputMachine_Returns_False()
        {
            bool ok = MachineInputHelper.InjectLive(new NotInput(), 'A');
            Assert.That(ok, Is.False);
        }

        // ----- InjectBatch -----

        [Test]
        public void InjectBatch_Matrix_Bypasses_PasteQueue()
        {
            MatrixFake m = new MatrixFake();
            PasteQueue q = new PasteQueue(framesBetweenBatches: 6);

            int n = MachineInputHelper.InjectBatch(m, "HI", q);

            Assert.That(n, Is.EqualTo(2));
            Assert.That(m.Queued, Is.EqualTo(new[] { 'H', 'I' }));
            // Pumping the queue must not deliver anything — matrix bypassed it.
            for (int i = 0; i < 10; i++) q.Tick(m);
            Assert.That(m.Latched, Is.Empty);
        }

        [Test]
        public void InjectBatch_Latch_Goes_Through_PasteQueue()
        {
            LatchFake m = new LatchFake();
            PasteQueue q = new PasteQueue(framesBetweenBatches: 0);

            int n = MachineInputHelper.InjectBatch(m, "AB", q);

            Assert.That(n, Is.EqualTo(2));
            // Without ticking, nothing is delivered.
            Assert.That(m.Latched, Is.Empty);
            q.Tick(m); q.Tick(m);
            Assert.That(m.Latched, Is.EqualTo(new[] { 'A', 'B' }));
        }

        [Test]
        public void InjectBatch_Empty_String_Is_Zero()
        {
            MatrixFake m = new MatrixFake();
            PasteQueue q = new PasteQueue(framesBetweenBatches: 6);

            Assert.That(MachineInputHelper.InjectBatch(m, "", q), Is.EqualTo(0));
            Assert.That(MachineInputHelper.InjectBatch(m, null!, q), Is.EqualTo(0));
            Assert.That(m.Queued, Is.Empty);
        }

        [Test]
        public void InjectBatch_NotInputMachine_Returns_Zero()
        {
            PasteQueue q = new PasteQueue(framesBetweenBatches: 6);
            Assert.That(MachineInputHelper.InjectBatch(new NotInput(), "abc", q), Is.EqualTo(0));
        }

        // ----- PasteQueue routes to TextInput unconditionally -----

        [Test]
        public void PasteQueue_Routes_To_TextInput()
        {
            // PRIMARY INVARIANT: kb.queue / kb.paste must deliver chars
            // unconditionally. PasteQueue.Tick calls TextInput on the
            // machine; machines never gate TextInput on mode, so the
            // chars always arrive regardless of host-level mode.
            LatchFake m = new LatchFake();
            PasteQueue q = new PasteQueue(framesBetweenBatches: 0);

            int n = MachineInputHelper.InjectBatch(m, "xy", q);
            Assert.That(n, Is.EqualTo(2));
            q.Tick(m);
            q.Tick(m);

            Assert.That(m.Latched, Is.EqualTo(new[] { 'x', 'y' }),
                "PasteQueue.Tick must drive TextInput; chars must arrive in order.");
        }
    }
}
