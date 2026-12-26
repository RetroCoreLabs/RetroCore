//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base;
using RetroCore.Machines.ZXSpectrum.Rom;
using NUnit.Framework;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// Typed text (the queue <c>kb.type</c> and pasting use) on a booted 48K, read back with
    /// <see cref="ZXSpectrumMachine.ReadScreenText"/>: the screen read itself, and a key typed
    /// twice in a row.
    /// </summary>
    [TestFixture]
    public sealed class ZXSpectrumTypingTests
    {
        /// <summary>
        /// The 48K boots to its copyright line, which the screen read finds as text.
        /// </summary>
        [Test]
        public void ScreenText_ReadsTheCopyrightLine()
        {
            ZXSpectrumMachine machine = Boot48K();

            string[] rows = machine.ReadScreenText();

            Assert.That(rows, Has.Length.EqualTo(24));
            Assert.That(rows[0], Has.Length.EqualTo(32));
            Assert.That(rows[23], Does.Contain("© 1982 Sinclair Research Ltd"), string.Join("\n", rows));
        }

        /// <summary>
        /// A key typed twice in a row must arrive twice: the queue must leave the key up long
        /// enough for the ROM to see it up before it presses it again. "1122" arrived as "12"
        /// while the queue ended the key-up gap at the next read of the key's half-row
        /// (2026-11-18).
        /// </summary>
        [Test]
        public void SameKeyTwice_ArrivesTwice()
        {
            ZXSpectrumMachine machine = Boot48K();
            IMatrixKeyboardMachine keyboard = machine;

            keyboard.QueueChar('1');
            keyboard.QueueChar('1');
            keyboard.QueueChar('2');
            keyboard.QueueChar('2');
            for (int i = 0; i < 2000 && machine.Keyboard.QueuedCount > 0; i++) machine.Run(10_000);
            for (int i = 0; i < 20; i++) machine.Run(20_000);

            string[] rows = machine.ReadScreenText();
            string all = string.Join("\n", rows);
            Assert.That(rows[22] + rows[23], Does.Contain("1122"), all);
        }

        // A 48K run until its copyright line is on the screen.
        private static ZXSpectrumMachine Boot48K()
        {
            Assert.That(ZXSpectrumRoms.Has48kRom, Is.True, "48.rom not present in ROOT/Machines/ZXSpectrum/ROMs");
            ZXSpectrumMachine machine = new ZXSpectrumMachine("48k");
            machine.Reset();
            for (int i = 0; i < 40; i++)
            {
                machine.Run(250_000);
                string[] rows = machine.ReadScreenText();
                if (rows[23].Contains("Sinclair", System.StringComparison.Ordinal))
                {
                    break;
                }
            }
            return machine;
        }
    }
}
