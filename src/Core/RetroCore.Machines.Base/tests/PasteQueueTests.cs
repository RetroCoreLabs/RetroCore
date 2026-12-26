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
    public sealed class PasteQueueTests
    {
        private sealed class LatchFake : IInputMachine
        {
            public readonly List<char> Latched = new List<char>();
            public void TextInput(char c) => Latched.Add(c);
            public void KeyDown(HostKey key) { }
            public void KeyUp(HostKey key) { }
        }

        [Test]
        public void Empty_Queue_Tick_Is_Noop()
        {
            PasteQueue q = new PasteQueue(framesBetweenBatches: 6);
            LatchFake m = new LatchFake();

            for (int i = 0; i < 100; i++) q.Tick(m);

            Assert.That(m.Latched, Is.Empty);
        }

        [Test]
        public void Enqueue_Then_Tick_Delivers_First_Char_Immediately()
        {
            PasteQueue q = new PasteQueue(framesBetweenBatches: 6);
            LatchFake m = new LatchFake();
            q.Enqueue("AB");

            q.Tick(m);

            Assert.That(m.Latched, Is.EqualTo(new[] { 'A' }));
        }

        [Test]
        public void Tick_Respects_Inter_Char_Delay()
        {
            PasteQueue q = new PasteQueue(framesBetweenBatches: 6);
            LatchFake m = new LatchFake();
            q.Enqueue("AB");

            q.Tick(m);                         // delivers 'A', countdown=6
            for (int i = 0; i < 6; i++) q.Tick(m);   // 6 decrement frames: 6→0
            Assert.That(m.Latched, Is.EqualTo(new[] { 'A' }));

            q.Tick(m);                         // delivery frame — countdown==0 → deliver 'B'
            Assert.That(m.Latched, Is.EqualTo(new[] { 'A', 'B' }));
        }

        [Test]
        public void Zero_Delay_Delivers_Each_Tick()
        {
            PasteQueue q = new PasteQueue(framesBetweenBatches: 0);
            LatchFake m = new LatchFake();
            q.Enqueue("AB");

            q.Tick(m); q.Tick(m);

            Assert.That(m.Latched, Is.EqualTo(new[] { 'A', 'B' }));
        }

        [Test]
        public void Enqueue_Empty_Or_Null_Is_Noop()
        {
            PasteQueue q = new PasteQueue(framesBetweenBatches: 0);
            LatchFake m = new LatchFake();

            q.Enqueue("");
            q.Enqueue(null!);
            for (int i = 0; i < 5; i++) q.Tick(m);

            Assert.That(m.Latched, Is.Empty);
        }

        [Test]
        public void Clear_Drops_Pending()
        {
            PasteQueue q = new PasteQueue(framesBetweenBatches: 0);
            LatchFake m = new LatchFake();
            q.Enqueue("ABC");

            q.Tick(m);                         // delivers 'A'
            q.Clear();
            for (int i = 0; i < 10; i++) q.Tick(m);

            Assert.That(m.Latched, Is.EqualTo(new[] { 'A' }));
        }

        [Test]
        public void Multiple_Enqueues_Concatenate()
        {
            PasteQueue q = new PasteQueue(framesBetweenBatches: 0);
            LatchFake m = new LatchFake();

            q.Enqueue("AB");
            q.Enqueue("CD");
            for (int i = 0; i < 4; i++) q.Tick(m);

            Assert.That(m.Latched, Is.EqualTo(new[] { 'A', 'B', 'C', 'D' }));
        }
    }
}
