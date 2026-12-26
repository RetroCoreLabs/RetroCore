//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Base.Tests
{
    /// <summary>Ring-buffer correctness tests — write / read / wrap / underrun fill / peek-recent.</summary>
    [TestFixture]
    public class AudioRingBufferTests
    {
        [Test]
        public void Write_ThenRead_DeliversSameSamples()
        {
            AudioRingBuffer rb = new AudioRingBuffer(16);
            rb.Write(0.1f);
            rb.Write(0.2f);
            rb.Write(0.3f);

            float[] destination = new float[3];
            int read = rb.Read(destination, 0, 3);
            Assert.That(read, Is.EqualTo(3));
            Assert.That(destination[0], Is.EqualTo(0.1f));
            Assert.That(destination[1], Is.EqualTo(0.2f));
            Assert.That(destination[2], Is.EqualTo(0.3f));
        }

        [Test]
        public void ReadSingle_UnderrunReturnsZero()
        {
            AudioRingBuffer rb = new AudioRingBuffer(4);
            Assert.That(rb.ReadSingle(), Is.EqualTo(0.0f));
        }

        [Test]
        public void Write_PastCapacity_ReturnsFalse()
        {
            AudioRingBuffer rb = new AudioRingBuffer(4);   // capacity 4 → holds 3 samples before full.
            Assert.That(rb.Write(1.0f), Is.True);
            Assert.That(rb.Write(2.0f), Is.True);
            Assert.That(rb.Write(3.0f), Is.True);
            Assert.That(rb.Write(4.0f), Is.False, "Fourth write hits the buffer-full condition.");
        }

        [Test]
        public void Read_FillsDeficitWithSilence()
        {
            AudioRingBuffer rb = new AudioRingBuffer(16);
            rb.Write(1.0f);
            float[] destination = new float[4];
            int read = rb.Read(destination, 0, 4);
            Assert.That(read, Is.EqualTo(1), "Only one sample was available.");
            Assert.That(destination[0], Is.EqualTo(1.0f));
            Assert.That(destination[1], Is.EqualTo(0.0f), "Silence filled for the shortfall.");
        }

        [Test]
        public void PeekRecent_ReadsWithoutConsuming()
        {
            AudioRingBuffer rb = new AudioRingBuffer(16);
            for (int i = 0; i < 5; i++) rb.Write((i + 1) * 0.1f);

            float[] peek = new float[3];
            int peeked = rb.PeekRecent(peek, 0, 3);
            Assert.That(peeked, Is.EqualTo(3));
            Assert.That(peek[0], Is.EqualTo(0.3f).Within(0.0001f));
            Assert.That(peek[1], Is.EqualTo(0.4f).Within(0.0001f));
            Assert.That(peek[2], Is.EqualTo(0.5f).Within(0.0001f));

            Assert.That(rb.Available, Is.EqualTo(5), "Peek must not consume.");
        }

        [Test]
        public void Clear_EmptiesBuffer()
        {
            AudioRingBuffer rb = new AudioRingBuffer(16);
            rb.Write(1.0f);
            rb.Clear();
            Assert.That(rb.Available, Is.EqualTo(0));
            Assert.That(rb.IsEmpty, Is.True);
        }
    }
}
