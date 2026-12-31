//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// What generated code relies on in <see cref="InstructionWindow"/> and <see cref="DataWindow"/>.
    /// </summary>
    [TestFixture]
    public class CacheWindowTests
    {
        private static readonly uint[] s_words = MakeWords();

        [Test]
        public void OpeningABlock_ForgetsWhatWasKnownOfItsPlace_AndOfNoOther()
        {
            InstructionWindow window = new InstructionWindow(manyBlocks: true) { NoTranslation = 7 };
            window.Open(0x4020, 1, s_words, 8);
            window.Open(0x4040, 1, s_words, 16);
            window.Translations[1] = 100;
            window.Translations[2] = 200;

            window.Open(0x5024, 0, s_words, 24);

            Assert.That(window.Translations[1], Is.EqualTo(7));
            Assert.That(window.Translations[2], Is.EqualTo(200));
            Assert.That(window.Keys[1], Is.EqualTo(InstructionWindow.Key(0x503C, 0)));
            Assert.That(window.Block(1).ToArray(), Is.EqualTo(s_words.AsSpan(24, 8).ToArray()));
        }

        [Test]
        public void TheKey_TellsTheModesApart()
        {
            Assert.That(InstructionWindow.Key(0x4020, 1), Is.Not.EqualTo(InstructionWindow.Key(0x4020, 0)));
        }

        [Test]
        public void ClosingOnePlace_LeavesTheOthers()
        {
            InstructionWindow window = new InstructionWindow(manyBlocks: true);
            window.Open(0x4020, 1, s_words, 8);
            window.Open(0x4040, 1, s_words, 16);

            window.Close(1);

            Assert.That(window.TryFetch(0x4020, 1, out _), Is.False);
            Assert.That(window.TryFetch(0x4044, 1, out uint word), Is.True);
            Assert.That(word, Is.EqualTo(s_words[17]));
        }

        // No aligned instruction address may match a closed place, or generated code goes to it.
        [Test]
        public void AClosedPlace_HasNoKeyAnAddressGives([Values] bool one)
        {
            InstructionWindow window = new InstructionWindow(manyBlocks: true);
            window.Open(0, 0, s_words, 0);
            if (one) window.Close(0);
            else window.Close();
            for (uint mode = 0; mode < 2; mode++) Assert.That(window.Keys[0], Is.Not.EqualTo(InstructionWindow.Key(0, mode)));
        }

        [Test]
        public void ADataWindow_SaysWhetherItsArraysArePinned()
        {
            DataWindow plain = new DataWindow(new uint[128], new int[128], new uint[128], new int[128], new uint[64]);
            Assert.That(plain.IsPinned, Is.False);
            uint[] words = new uint[64];
            DataWindow pinned = new DataWindow(new uint[128], new int[128], new uint[128], new int[128], words, pinned: true);
            Assert.That(pinned.IsPinned, Is.True);
            Assert.That(pinned.Words, Is.SameAs(words));
        }

        private static uint[] MakeWords()
        {
            uint[] words = new uint[32];
            for (int i = 0; i < words.Length; i++) words[i] = 0x100u + (uint)i;
            return words;
        }
    }
}
