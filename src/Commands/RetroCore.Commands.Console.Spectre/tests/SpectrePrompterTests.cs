//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using Spectre.Console.Testing;

namespace RetroCore.Commands.Console.Spectre.Tests
{
    [TestFixture]
    public sealed class SpectrePrompterTests
    {
        private TestConsole _console = null!;

        [SetUp]
        public void SetUp()
        {
            _console = new TestConsole();
            _console.Profile.Capabilities.Ansi = true;
            _console.Profile.Capabilities.Interactive = true;
        }

        [TearDown]
        public void TearDown()
        {
            _console.Dispose();
        }

        // Regression for demo menu.ini crash:
        //   Unhandled exception: Page size must be greater or equal to 3.
        // A MENUSTART with 2 options produced an argc=2 list; Spectre's
        // SelectionPrompt.PageSize requires >= 3. The prompter must clamp.
        [Test]
        public void Choose_With_Two_Options_Does_Not_Throw_On_PageSize()
        {
            _console.Input.PushKey(ConsoleKey.Enter);   // accept the default highlighted choice

            SpectreCommandPrompter prompter = new SpectreCommandPrompter(_console);
            int? picked = prompter.Choose(
                title: "Pick two",
                options: new[] { "first", "second" },
                defaultIndex: 0,
                timeout: null);

            Assert.That(picked, Is.Not.Null);
            Assert.That(picked!.Value, Is.InRange(0, 1));
        }

        [Test]
        public void Choose_With_One_Option_Does_Not_Throw_On_PageSize()
        {
            _console.Input.PushKey(ConsoleKey.Enter);

            SpectreCommandPrompter prompter = new SpectreCommandPrompter(_console);
            int? picked = prompter.Choose(
                title: "Only one",
                options: new[] { "only" },
                defaultIndex: 0,
                timeout: null);

            Assert.That(picked, Is.EqualTo(0));
        }

        [Test]
        public void Choose_Null_Or_Empty_Options_Returns_Null()
        {
            SpectreCommandPrompter prompter = new SpectreCommandPrompter(_console);
            int? picked = prompter.Choose(
                title: "empty",
                options: Array.Empty<string>(),
                defaultIndex: 0,
                timeout: null);

            Assert.That(picked, Is.Null);
        }
    }
}
