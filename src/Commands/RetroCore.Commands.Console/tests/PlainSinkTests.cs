//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Commands.Console.Output;
using NUnit.Framework;

namespace RetroCore.Commands.Console.Tests
{
    [TestFixture]
    public sealed class PlainSinkTests
    {
        [Test]
        public void Table_Renders_Aligned_Columns()
        {
            TableModel t = new TableModel("Name", "Size");
            t.AddRow("alpha", "12");
            t.AddRow("bravo", "123456");

            StringWriter sw = new StringWriter();
            PlainConsoleOutputSink sink = new PlainConsoleOutputSink(sw, sw);
            sink.WriteTable(t);

            string output = sw.ToString();
            Assert.That(output, Does.Contain("Name"));
            Assert.That(output, Does.Contain("Size"));
            Assert.That(output, Does.Contain("alpha"));
            Assert.That(output, Does.Contain("123456"));
            // Separator line is emitted.
            Assert.That(output, Does.Contain("----"));
        }

        [Test]
        public void Tree_Renders_Ascii_Indentation()
        {
            TreeNode root = new TreeNode("root");
            root.AddChild("child-1");
            TreeNode c2 = root.AddChild("child-2");
            c2.AddChild("grand-1");

            StringWriter sw = new StringWriter();
            PlainConsoleOutputSink sink = new PlainConsoleOutputSink(sw, sw);
            sink.WriteTree(new TreeModel(root));

            string output = sw.ToString();
            Assert.That(output, Does.Contain("root"));
            Assert.That(output, Does.Contain("child-1"));
            Assert.That(output, Does.Contain("grand-1"));
            // ASCII glyphs present.
            Assert.That(output, Does.Contain("+-- ").Or.Contain("|-- "));
        }

        [Test]
        public void Progress_Renders_Percentage()
        {
            StringWriter sw = new StringWriter();
            PlainConsoleOutputSink sink = new PlainConsoleOutputSink(sw, sw);
            sink.WriteProgress(new ProgressModel("Loading", 0.25, "step 1"));
            string output = sw.ToString();
            Assert.That(output, Does.Contain("Loading"));
            Assert.That(output, Does.Contain("25%"));
            Assert.That(output, Does.Contain("step 1"));
        }

        [Test]
        public void Indeterminate_Progress_Rendered_With_Ellipsis()
        {
            StringWriter sw = new StringWriter();
            PlainConsoleOutputSink sink = new PlainConsoleOutputSink(sw, sw);
            sink.WriteProgress(ProgressModel.Indeterminate("Waiting"));
            Assert.That(sw.ToString(), Does.Contain("Waiting ..."));
        }

        [Test]
        public void Error_Goes_To_Stderr()
        {
            StringWriter stdout = new StringWriter();
            StringWriter stderr = new StringWriter();
            PlainConsoleOutputSink sink = new PlainConsoleOutputSink(stdout, stderr);
            sink.WriteError("boom");
            Assert.That(stderr.ToString(), Does.Contain("boom"));
            Assert.That(stdout.ToString(), Is.Empty);
        }
    }
}
