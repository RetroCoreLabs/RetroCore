//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Ibm.Diagnostics;
using NUnit.Framework;

namespace RetroCore.Chips.Ibm.Tests
{
    [TestFixture]
    public class PostCodePortTests
    {
        [Test]
        public void DefaultPort_is_80h()
        {
            PostCodePort post = new PostCodePort();
            Assert.That(post.StartPort, Is.EqualTo(0x80u));
            Assert.That(post.EndPort, Is.EqualTo(0x80u));
            Assert.That(post.IsMappedPort(0x80), Is.True);
            Assert.That(post.IsMappedPort(0x81), Is.False);
        }

        [Test]
        public void CustomPort_is_honoured()
        {
            PostCodePort post = new PostCodePort(0x90);
            Assert.That(post.StartPort, Is.EqualTo(0x90u));
            Assert.That(post.IsMappedPort(0x90), Is.True);
            Assert.That(post.IsMappedPort(0x80), Is.False);
        }

        [Test]
        public void Write_latches_last_code_and_counts()
        {
            PostCodePort post = new PostCodePort();
            post.WritePort(0x80, 0x01);
            post.WritePort(0x80, 0xC3);

            Assert.That(post.LastPostCode, Is.EqualTo(0xC3));
            Assert.That(post.PostCodeCount, Is.EqualTo(2));
        }

        [Test]
        public void Read_returns_last_latched_code_without_side_effect()
        {
            PostCodePort post = new PostCodePort();
            post.WritePort(0x80, 0x42);

            Assert.That(post.ReadPort(0x80), Is.EqualTo(0x42));
            // Reading must not advance the count.
            Assert.That(post.PostCodeCount, Is.EqualTo(1));
            Assert.That(post.ReadPort(0x80), Is.EqualTo(0x42));
            Assert.That(post.PostCodeCount, Is.EqualTo(1));
        }

        [Test]
        public void Peek_matches_read_and_has_no_side_effect()
        {
            PostCodePort post = new PostCodePort();
            post.WritePort(0x80, 0x55);
            // PeekPort is the IIODevice default-interface method (not overridden here).
            Assert.That(((IIODevice)post).PeekPort(0x80), Is.EqualTo(0x55));
            Assert.That(post.PostCodeCount, Is.EqualTo(1));
        }

        [Test]
        public void OnPostCode_event_fires_with_code_and_sequence()
        {
            PostCodePort post = new PostCodePort();
            byte lastCode = 0;
            int lastSeq = 0;
            int fired = 0;
            post.OnPostCode += (code, seq) => { lastCode = code; lastSeq = seq; fired++; };

            post.WritePort(0x80, 0x01);
            post.WritePort(0x80, 0xFF);

            Assert.That(fired, Is.EqualTo(2));
            Assert.That(lastCode, Is.EqualTo(0xFF));
            Assert.That(lastSeq, Is.EqualTo(2));
        }

        [Test]
        public void Reset_clears_code_and_count()
        {
            PostCodePort post = new PostCodePort();
            post.WritePort(0x80, 0x99);
            post.Reset();

            Assert.That(post.LastPostCode, Is.EqualTo(0x00));
            Assert.That(post.PostCodeCount, Is.EqualTo(0));
        }

        [Test]
        public void DecodePostCode_known_codes()
        {
            Assert.That(PostCodePort.DecodePostCode(0x01), Is.EqualTo("POST started"));
            Assert.That(PostCodePort.DecodePostCode(0xFF), Does.Contain("SUCCESS"));
        }

        [Test]
        public void DecodePostCode_unknown_code_is_empty()
        {
            Assert.That(PostCodePort.DecodePostCode(0x7A), Is.Empty);
        }
    }
}
