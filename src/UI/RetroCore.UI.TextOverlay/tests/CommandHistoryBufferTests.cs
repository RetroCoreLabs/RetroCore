//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.UI.TextOverlay.Tests
{
    [TestFixture]
    public sealed class CommandHistoryBufferTests
    {
        [Test]
        public void Ctor_Rejects_Non_Positive_Capacity()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new CommandHistoryBuffer(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new CommandHistoryBuffer(-1));
        }

        [Test]
        public void Empty_Buffer_Up_And_Down_Return_Empty()
        {
            CommandHistoryBuffer h = new CommandHistoryBuffer(8);

            Assert.That(h.Count, Is.EqualTo(0));
            Assert.That(h.Up(), Is.EqualTo(string.Empty));
            Assert.That(h.Down(), Is.EqualTo(string.Empty));
        }

        [Test]
        public void Append_Ignores_Empty_And_Whitespace()
        {
            CommandHistoryBuffer h = new CommandHistoryBuffer(8);
            h.Append(null!);
            h.Append("");
            h.Append("   ");
            Assert.That(h.Count, Is.EqualTo(0));
        }

        [Test]
        public void Append_Ignores_Consecutive_Duplicates()
        {
            CommandHistoryBuffer h = new CommandHistoryBuffer(8);
            h.Append("help");
            h.Append("help");
            h.Append("help");
            Assert.That(h.Count, Is.EqualTo(1));
        }

        [Test]
        public void Append_Replaces_Oldest_When_Full()
        {
            CommandHistoryBuffer h = new CommandHistoryBuffer(3);
            h.Append("a");
            h.Append("b");
            h.Append("c");
            h.Append("d");  // evicts "a"
            h.Append("e");  // evicts "b"

            Assert.That(h.Count, Is.EqualTo(3));
            Assert.That(h.Peek(0), Is.EqualTo("c"));
            Assert.That(h.Peek(1), Is.EqualTo("d"));
            Assert.That(h.Peek(2), Is.EqualTo("e"));
        }

        [Test]
        public void Up_Walks_Backward_And_Clamps_At_Oldest()
        {
            CommandHistoryBuffer h = new CommandHistoryBuffer(8);
            h.Append("a");
            h.Append("b");
            h.Append("c");

            Assert.That(h.Up(), Is.EqualTo("c"));
            Assert.That(h.Up(), Is.EqualTo("b"));
            Assert.That(h.Up(), Is.EqualTo("a"));
            Assert.That(h.Up(), Is.EqualTo("a"), "Further Up at the oldest entry clamps");
        }

        [Test]
        public void Down_Walks_Forward_And_Returns_Empty_At_Prompt_Position()
        {
            CommandHistoryBuffer h = new CommandHistoryBuffer(8);
            h.Append("a");
            h.Append("b");
            h.Append("c");

            h.Up(); h.Up(); h.Up();   // cursor at "a"
            Assert.That(h.Down(), Is.EqualTo("b"));
            Assert.That(h.Down(), Is.EqualTo("c"));
            Assert.That(h.Down(), Is.EqualTo(string.Empty), "Past the newest entry returns empty — host clears editor");
            Assert.That(h.Down(), Is.EqualTo(string.Empty), "Clamps at the prompt position");
        }

        [Test]
        public void Append_Resets_Cursor_To_Prompt()
        {
            CommandHistoryBuffer h = new CommandHistoryBuffer(8);
            h.Append("a");
            h.Append("b");
            h.Up();                   // cursor at "b"
            h.Up();                   // cursor at "a"
            h.Append("new");          // should reset cursor to prompt
            Assert.That(h.Up(), Is.EqualTo("new"),
                "Up after Append should start at the newest entry, not wherever the cursor was");
        }

        [Test]
        public void ResetCursor_Moves_Back_To_Prompt()
        {
            CommandHistoryBuffer h = new CommandHistoryBuffer(8);
            h.Append("a");
            h.Up();
            h.ResetCursor();
            Assert.That(h.Down(), Is.EqualTo(string.Empty));
            Assert.That(h.Up(), Is.EqualTo("a"));
        }

        [Test]
        public void Peek_OutOfRange_Throws()
        {
            CommandHistoryBuffer h = new CommandHistoryBuffer(8);
            h.Append("a");
            Assert.Throws<ArgumentOutOfRangeException>(() => { _ = h.Peek(-1); });
            Assert.Throws<ArgumentOutOfRangeException>(() => { _ = h.Peek(1); });
        }
    }
}
