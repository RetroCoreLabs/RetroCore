//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;

using NUnit.Framework;

using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.History;
using RetroCore.Commands.Registry;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary>
    /// Tests the <c>history</c> command and the store of typed lines behind it.
    /// </summary>
    [TestFixture]
    public sealed class HistoryCommandModuleTests
    {
        /// <summary>
        /// Alone it shows every line with its number, oldest first; the same line twice in a row counts once.
        /// </summary>
        [Test]
        public void Alone_ShowsEveryLineWithItsNumber()
        {
            RecordingContext ctx = Run("history", "machine.list", "machine.create nd100", "machine.create nd100", "  ", "device.boot BD0");

            Assert.That(ctx.Sink.Lines, Is.EqualTo(new[]
            {
                "    1  machine.list",
                "    2  machine.create nd100",
                "    3  device.boot BD0",
            }));
        }

        /// <summary>
        /// A text shows only the lines with it, in any case, and they keep their numbers.
        /// </summary>
        [Test]
        public void WithAText_ShowsTheLinesWithItInThem()
        {
            RecordingContext ctx = Run("history MACHINE", "machine.list", "device.boot BD0", "machine.info");

            Assert.That(ctx.Sink.Lines, Is.EqualTo(new[] { "    1  machine.list", "    3  machine.info" }));
        }

        /// <summary>
        /// <c>--count</c> takes the newest lines, counted after the text has picked them.
        /// </summary>
        [Test]
        public void WithACount_ShowsTheNewest()
        {
            Assert.That(Run("history --count 2", "a", "b", "c").Sink.Lines, Is.EqualTo(new[] { "    2  b", "    3  c" }));
            Assert.That(Run("history x --count 1", "x1", "x2", "b").Sink.Lines, Is.EqualTo(new[] { "    2  x2" }));
            Assert.That(Run("history \"a b\" --count 1", "a b 1", "a b 2", "a").Sink.Lines, Is.EqualTo(new[] { "    2  a b 2" }));
        }

        /// <summary>
        /// Nothing to show and a count below zero are said in words.
        /// </summary>
        [Test]
        public void NothingToShow_IsSaid()
        {
            Assert.That(Run("history").Sink.Lines, Is.EqualTo(new[] { "No commands have been typed yet." }));
            Assert.That(Run("history zzz", "a").Sink.Lines, Is.EqualTo(new[] { "No typed command has 'zzz' in it." }));
            Assert.That(Run("history --count=-1", "a").Sink.Errors, Is.EqualTo(new[] { "--count takes 0 or more." }));
        }

        /// <summary>
        /// When the store is full the oldest line goes and the others keep their numbers.
        /// </summary>
        [Test]
        public void AFullStore_DropsTheOldest_AndKeepsTheNumbers()
        {
            TypedCommandHistory history = new TypedCommandHistory();
            for (int i = 1; i <= TypedCommandHistory.Capacity + 3; i++) history.Add("line " + i.ToString(CultureInfo.InvariantCulture));

            string[] lines = history.Copy(out long first);

            Assert.That(lines, Has.Length.EqualTo(TypedCommandHistory.Capacity));
            Assert.That(first, Is.EqualTo(4));
            Assert.That(lines[0], Is.EqualTo("line 4"));
            Assert.That(lines[^1], Is.EqualTo("line 503"));
        }

        private static RecordingContext Run(string line, params string[] typed)
        {
            TypedCommandHistory history = new TypedCommandHistory();
            for (int i = 0; i < typed.Length; i++) history.Add(typed[i]);
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new HistoryCommandModule(history));
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            new CommandDispatcher(registry).InvokeText(line, ctx);
            return ctx;
        }
    }
}
