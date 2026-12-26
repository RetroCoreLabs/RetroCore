//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Console.Host;
using NUnit.Framework;

namespace RetroCore.Commands.Console.Tests
{
    [TestFixture]
    public sealed class HistoryBufferTests
    {
        [Test]
        public void Append_And_Recall_Last()
        {
            ConsoleHistoryBuffer h = new ConsoleHistoryBuffer(8);
            h.Append("one");
            h.Append("two");
            Assert.That(h.Count, Is.EqualTo(2));
            Assert.That(h.Peek(0), Is.EqualTo("one"));
            Assert.That(h.Peek(1), Is.EqualTo("two"));
        }

        [Test]
        public void Append_Drops_Empty_And_Duplicate()
        {
            ConsoleHistoryBuffer h = new ConsoleHistoryBuffer(8);
            h.Append("one");
            h.Append("one");     // duplicate
            h.Append("   ");     // whitespace
            h.Append("");        // empty
            Assert.That(h.Count, Is.EqualTo(1));
        }

        [Test]
        public void Ring_Wraps_At_Capacity()
        {
            ConsoleHistoryBuffer h = new ConsoleHistoryBuffer(3);
            h.Append("a");
            h.Append("b");
            h.Append("c");
            h.Append("d");   // drops "a"
            Assert.That(h.Count, Is.EqualTo(3));
            Assert.That(h.Peek(0), Is.EqualTo("b"));
            Assert.That(h.Peek(2), Is.EqualTo("d"));
        }

        [Test]
        public void Up_Down_Navigate_History()
        {
            ConsoleHistoryBuffer h = new ConsoleHistoryBuffer(8);
            h.Append("one");
            h.Append("two");
            h.Append("three");
            Assert.That(h.Up(), Is.EqualTo("three"));
            Assert.That(h.Up(), Is.EqualTo("two"));
            Assert.That(h.Up(), Is.EqualTo("one"));
            Assert.That(h.Down(), Is.EqualTo("two"));
            Assert.That(h.Down(), Is.EqualTo("three"));
            Assert.That(h.Down(), Is.EqualTo(string.Empty));
        }

        [Test]
        public void BangBang_Recalls_Last()
        {
            ConsoleHistoryBuffer h = new ConsoleHistoryBuffer(8);
            h.Append("hello");
            h.Append("world");
            Assert.That(h.ExpandHistoryReferences("!!"), Is.EqualTo("world"));
        }

        [Test]
        public void BangNumber_Recalls_By_Index()
        {
            ConsoleHistoryBuffer h = new ConsoleHistoryBuffer(8);
            h.Append("one");
            h.Append("two");
            h.Append("three");
            Assert.That(h.ExpandHistoryReferences("!2"), Is.EqualTo("two"));
        }

        [Test]
        public void BangPrefix_Recalls_Most_Recent_Matching()
        {
            ConsoleHistoryBuffer h = new ConsoleHistoryBuffer(8);
            h.Append("mount foo");
            h.Append("list");
            h.Append("mount bar");
            Assert.That(h.ExpandHistoryReferences("!mount"), Is.EqualTo("mount bar"));
        }

        [Test]
        public void Unrecognized_Expansion_Passes_Through()
        {
            ConsoleHistoryBuffer h = new ConsoleHistoryBuffer(8);
            h.Append("hello");
            Assert.That(h.ExpandHistoryReferences("!xyz"), Is.EqualTo("!xyz"));
        }
    }
}
