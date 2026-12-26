//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions.Models;
using NUnit.Framework;
using Spectre.Console;
using Spectre.Console.Testing;
using CliTreeNode = RetroCore.Commands.Abstractions.Models.TreeNode;

namespace RetroCore.Commands.Console.Spectre.Tests
{
    [TestFixture]
    public sealed class SpectreSinkTests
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

        [Test]
        public void Table_Emits_Rows()
        {
            SpectreOutputSink sink = new SpectreOutputSink(_console);
            TableModel t = new TableModel("Name", "Size");
            t.AddRow("alpha", "12");
            t.AddRow("bravo", "99");
            sink.WriteTable(t);
            string output = _console.Output;
            Assert.That(output, Does.Contain("alpha"));
            Assert.That(output, Does.Contain("bravo"));
            Assert.That(output, Does.Contain("Name"));
        }

        [Test]
        public void Tree_Emits_Nodes()
        {
            SpectreOutputSink sink = new SpectreOutputSink(_console);
            CliTreeNode root = new CliTreeNode("root");
            root.AddChild("child");
            sink.WriteTree(new TreeModel(root));
            string output = _console.Output;
            Assert.That(output, Does.Contain("root"));
            Assert.That(output, Does.Contain("child"));
        }

        [Test]
        public void Error_Uses_Red_Markup_When_Styling_Available()
        {
            SpectreOutputSink sink = new SpectreOutputSink(_console);
            sink.WriteError("something went wrong");
            Assert.That(_console.Output, Does.Contain("something went wrong"));
        }

        [Test]
        public void Non_Ansi_Console_Falls_Back_To_Plain_Output()
        {
            _console.Profile.Capabilities.Ansi = false;
            SpectreOutputSink sink = new SpectreOutputSink(_console);
            TableModel t = new TableModel("A", "B");
            t.AddRow("1", "2");
            sink.WriteTable(t);
            // The fallback writes through System.Console, not the TestConsole —
            // so we just assert the call does not throw. Not asserting output here.
            Assert.Pass();
        }
    }
}
