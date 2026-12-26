//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// Verifies the triple-buffered framebuffer hand-off: freshness gating, latest-wins
    /// publication, and per-slot resolution carrying.
    /// </summary>
    [TestFixture]
    public sealed class FrameBufferExchangeTests
    {
        /// <summary>
        /// A freshly constructed exchange has no frame to consume.
        /// </summary>
        [Test]
        public void TryConsume_BeforeAnyPublish_ReturnsFalse()
        {
            FrameBufferExchange exchange = new FrameBufferExchange();

            bool got = exchange.TryConsume(out uint[]? buffer, out int width, out int height);

            Assert.That(got, Is.False);
            Assert.That(buffer, Is.Null);
            Assert.That(width, Is.Zero);
            Assert.That(height, Is.Zero);
        }

        /// <summary>
        /// A published frame is delivered with its exact pixels and dimensions.
        /// </summary>
        [Test]
        public void PublishThenConsume_DeliversPixelsAndDimensions()
        {
            FrameBufferExchange exchange = new FrameBufferExchange();

            Span<uint> write = exchange.BeginWrite(2, 2);
            write[0] = 0x11111111u;
            write[1] = 0x22222222u;
            write[2] = 0x33333333u;
            write[3] = 0x44444444u;
            exchange.Publish();

            bool got = exchange.TryConsume(out uint[]? buffer, out int width, out int height);

            Assert.That(got, Is.True);
            Assert.That(width, Is.EqualTo(2));
            Assert.That(height, Is.EqualTo(2));
            Assert.That(buffer, Is.Not.Null);
            Assert.That(buffer![0], Is.EqualTo(0x11111111u));
            Assert.That(buffer[3], Is.EqualTo(0x44444444u));
        }

        /// <summary>
        /// After consuming, a second consume with no new publish returns false (frame not stale-served).
        /// </summary>
        [Test]
        public void Consume_Twice_WithoutRepublish_SecondReturnsFalse()
        {
            FrameBufferExchange exchange = new FrameBufferExchange();

            exchange.BeginWrite(1, 1)[0] = 0xABCDEF01u;
            exchange.Publish();

            Assert.That(exchange.TryConsume(out _, out _, out _), Is.True);
            Assert.That(exchange.TryConsume(out _, out _, out _), Is.False);
        }

        /// <summary>
        /// When the producer publishes several frames before the consumer reads, the consumer
        /// receives the newest one and the intermediate frames are dropped.
        /// </summary>
        [Test]
        public void MultiplePublishes_BeforeConsume_DeliversNewest()
        {
            FrameBufferExchange exchange = new FrameBufferExchange();

            exchange.BeginWrite(1, 1)[0] = 100u;
            exchange.Publish();
            exchange.BeginWrite(1, 1)[0] = 200u;
            exchange.Publish();
            exchange.BeginWrite(1, 1)[0] = 300u;
            exchange.Publish();

            bool got = exchange.TryConsume(out uint[]? buffer, out _, out _);

            Assert.That(got, Is.True);
            Assert.That(buffer![0], Is.EqualTo(300u));
        }

        /// <summary>
        /// A resolution change between frames is reflected in the consumed dimensions.
        /// </summary>
        [Test]
        public void ResolutionChange_BetweenFrames_IsCarriedThrough()
        {
            FrameBufferExchange exchange = new FrameBufferExchange();

            exchange.BeginWrite(4, 2);
            exchange.Publish();
            Assert.That(exchange.TryConsume(out _, out int w1, out int h1), Is.True);
            Assert.That(w1, Is.EqualTo(4));
            Assert.That(h1, Is.EqualTo(2));

            exchange.BeginWrite(8, 8);
            exchange.Publish();
            Assert.That(exchange.TryConsume(out _, out int w2, out int h2), Is.True);
            Assert.That(w2, Is.EqualTo(8));
            Assert.That(h2, Is.EqualTo(8));
        }
    }
}
