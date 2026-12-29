//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;

using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// Verifies FIFO ordering, capacity rounding, full-ring drop behaviour, and payload fidelity
    /// of the single-producer/single-consumer input ring.
    /// </summary>
    [TestFixture]
    public sealed class InputEventQueueTests
    {
        /// <summary>
        /// Events are dequeued in the same order they were enqueued.
        /// </summary>
        [Test]
        public void EnqueueDequeue_PreservesFifoOrder()
        {
            InputEventQueue queue = new InputEventQueue(8);

            Assert.That(queue.TryEnqueue(HostInputEvent.KeyDown(HostKey.A)), Is.True);
            Assert.That(queue.TryEnqueue(HostInputEvent.KeyDown(HostKey.B)), Is.True);
            Assert.That(queue.TryEnqueue(HostInputEvent.Text('x')), Is.True);

            Assert.That(queue.TryDequeue(out HostInputEvent first), Is.True);
            Assert.That(first.Kind, Is.EqualTo(HostInputEventKind.KeyDown));
            Assert.That(first.Key, Is.EqualTo(HostKey.A));

            Assert.That(queue.TryDequeue(out HostInputEvent second), Is.True);
            Assert.That(second.Key, Is.EqualTo(HostKey.B));

            Assert.That(queue.TryDequeue(out HostInputEvent third), Is.True);
            Assert.That(third.Kind, Is.EqualTo(HostInputEventKind.TextInput));
            Assert.That(third.Character, Is.EqualTo('x'));

            Assert.That(queue.TryDequeue(out _), Is.False);
        }

        /// <summary>
        /// Dequeue on an empty ring returns false with a default event.
        /// </summary>
        [Test]
        public void Dequeue_WhenEmpty_ReturnsFalse()
        {
            InputEventQueue queue = new InputEventQueue(4);

            Assert.That(queue.TryDequeue(out HostInputEvent evt), Is.False);
            Assert.That(evt.Kind, Is.EqualTo(HostInputEventKind.KeyDown));
        }

        /// <summary>
        /// A ring requested with a non-power-of-two capacity rounds up and still holds at least
        /// capacity-minus-one usable slots (one slot is reserved to distinguish full from empty).
        /// </summary>
        [Test]
        public void Capacity_RoundsUpToPowerOfTwo_AndDropsWhenFull()
        {
            // Request 3 -> rounds up to 4 -> 3 usable slots before full.
            InputEventQueue queue = new InputEventQueue(3);

            Assert.That(queue.TryEnqueue(HostInputEvent.KeyDown(HostKey.A)), Is.True);
            Assert.That(queue.TryEnqueue(HostInputEvent.KeyDown(HostKey.B)), Is.True);
            Assert.That(queue.TryEnqueue(HostInputEvent.KeyDown(HostKey.C)), Is.True);

            // Fourth enqueue overflows the 4-slot ring and is dropped.
            Assert.That(queue.TryEnqueue(HostInputEvent.KeyDown(HostKey.D)), Is.False);
            Assert.That(queue.DroppedCount, Is.EqualTo(1));
        }

        /// <summary>
        /// Pointer and keyboard joystick payloads survive a round trip intact.
        /// </summary>
        [Test]
        public void PointerAndControllerKey_PayloadsRoundTrip()
        {
            InputEventQueue queue = new InputEventQueue(8);

            queue.TryEnqueue(HostInputEvent.Pointer(5, -3, button1: true, button2: false, button3: false));
            queue.TryEnqueue(HostInputEvent.ControllerKeyDown(HostKey.NumPad8));

            Assert.That(queue.TryDequeue(out HostInputEvent pointer), Is.True);
            Assert.That(pointer.Kind, Is.EqualTo(HostInputEventKind.PointerMove));
            Assert.That(pointer.DeltaX, Is.EqualTo(5));
            Assert.That(pointer.DeltaY, Is.EqualTo(-3));
            Assert.That(pointer.Button1, Is.True);
            Assert.That(pointer.Button2, Is.False);

            Assert.That(queue.TryDequeue(out HostInputEvent joystick), Is.True);
            Assert.That(joystick.Kind, Is.EqualTo(HostInputEventKind.ControllerKeyDown));
            Assert.That(joystick.Key, Is.EqualTo(HostKey.NumPad8));
        }

        /// <summary>
        /// The ring wraps correctly: enqueue/dequeue cycling past capacity keeps working.
        /// </summary>
        [Test]
        public void Ring_WrapsAround_OverManyCycles()
        {
            InputEventQueue queue = new InputEventQueue(4);

            // 20 cycles of single enqueue+dequeue forces the head/tail to wrap several times.
            for (int i = 0; i < 20; i++)
            {
                Assert.That(queue.TryEnqueue(HostInputEvent.Text((char)('a' + (i % 26)))), Is.True);
                Assert.That(queue.TryDequeue(out HostInputEvent evt), Is.True);
                Assert.That(evt.Character, Is.EqualTo((char)('a' + (i % 26))));
            }

            Assert.That(queue.DroppedCount, Is.Zero);
        }
    }
}
