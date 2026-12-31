//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Input;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Verifies that <see cref="KeyTops"/> moves, sizes and colours keys by their print and leaves what
    /// they send alone.
    /// </summary>
    [TestFixture]
    public sealed class KeyTopsTests
    {
        /// <summary>
        /// A placed key gets place, size, colour, print and form; its output stays.
        /// </summary>
        [Test]
        public void Key_ChangesTheLookAndKeepsTheOutput()
        {
            KeyShape shape = new KeyShape(KeyCorner.TopLeft, 0.5, 1);
            KeyboardLayout layout = new KeyTops(Source(), "#102030")
                .Key("RETURN", 2.5, 3.25, 1.5, 2, "#405060", "Enter", shape).Build();

            KeyDefinition key = layout.Sections[0].Keys[2];
            Assert.That((key.Row, key.Column, key.Width, key.Height), Is.EqualTo((2.5, 3.25, 1.5, 2.0)));
            Assert.That(key.ColorKey, Is.EqualTo("#405060"));
            Assert.That(key.Legends[0].Text, Is.EqualTo("Enter"));
            Assert.That(key.Shape, Is.SameAs(shape));
            Assert.That(key.Outputs[0].Key, Is.EqualTo(HostKey.Return));
            Assert.That(layout.Sections[0].Keys[0].ColorKey, Is.EqualTo("#102030"), "a key that is not named");
        }

        /// <summary>
        /// Places count from the corner of the whole keyboard, also for a key in a section of its own.
        /// </summary>
        [Test]
        public void Row_CountsFromTheCornerOfTheWholeKeyboard()
        {
            KeyboardLayout layout = new KeyTops(Source()).Row(1, 2, "A B").Row(4, 12, "A").Build();

            Assert.That(layout.Sections[0].Keys[0].Column, Is.EqualTo(2));
            Assert.That(layout.Sections[0].Keys[1].Column, Is.EqualTo(3));
            KeyboardSection pad = layout.Sections[1];
            Assert.That((pad.OriginRow + pad.Keys[0].Row, pad.OriginColumn + pad.Keys[0].Column), Is.EqualTo((4.0, 12.0)));
        }

        /// <summary>
        /// Every key with the name is painted, and a name that no key has is an error, so that a table
        /// with a slip in it is found.
        /// </summary>
        [Test]
        public void ANameThatNoKeyHas_IsAnError()
        {
            KeyTops keys = new KeyTops(Source()).Paint("#112233", "A");
            KeyboardLayout layout = keys.Build();
            Assert.That(layout.Sections[0].Keys[0].ColorKey, Is.EqualTo("#112233"));
            Assert.That(layout.Sections[1].Keys[0].ColorKey, Is.EqualTo("#112233"));

            Assert.Throws<ArgumentException>(() => keys.Paint("#112233", "Q"));
            keys.Key("B", 0, 0);
            Assert.Throws<ArgumentException>(() => keys.Key("B", 0, 1), "B is placed already");
        }

        /// <summary>
        /// Keys that were not placed can be left out.
        /// </summary>
        [Test]
        public void Build_OnlyPlaced_LeavesTheOthersOut()
        {
            KeyboardLayout layout = new KeyTops(Source()).Key("B", 0, 0).Build(onlyPlaced: true);
            Assert.That(layout.Sections[0].Keys.Count, Is.EqualTo(1));
            Assert.That(layout.Sections[1].Keys.Count, Is.Zero);
        }

        private static KeyboardLayout Source()
        {
            return new KeyboardLayoutBuilder("test", "Test")
                .Section("main").Row().Char('A').Char('B').Special("RETURN", HostKey.Return)
                .Section("pad", 1, 10).Row().Char('A')
                .Build();
        }
    }
}
