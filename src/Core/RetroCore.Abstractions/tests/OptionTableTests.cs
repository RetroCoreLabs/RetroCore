//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.CommandLine;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// The general command-line reader on its own: every kind of value, both ways of writing a
    /// value, the error text, the other arguments, options that need another one, and the help
    /// text built from the same table.
    /// </summary>
    [TestFixture]
    public class OptionTableTests
    {
        /// <summary>Builds a table with one option of each kind.</summary>
        private static OptionTable Table()
        {
            return new OptionTable().Add(
                new OptionSpec { Name = "--help", Aliases = new[] { "-h" }, Kind = OptionKind.Flag, Help = "Shows this help." },
                new OptionSpec { Name = "--machine", Kind = OptionKind.Text, ValueHint = "<id>", ValueWhat = "a machine id", Help = "Starts a machine.", IniLine = "machine.create <id>" },
                new OptionSpec { Name = "--count", Kind = OptionKind.Integer, Min = 1, Max = 9, Help = "How many." },
                new OptionSpec { Name = "--speed", Kind = OptionKind.Percent, Min = 10, Max = 1000, ValueHint = "<percent>", Help = "Speed." },
                new OptionSpec { Name = "--model", Kind = OptionKind.Choice, Choices = new[] { "ci", "cx" }, Requires = "--machine", RequiresText = "--machine mac", RequiresWhy = "only the Mac has models", Help = "Model.", Hosts = new[] { "cli" }, IgnoredNote = "not read here." },
                new OptionSpec { Name = "--script", Kind = OptionKind.ExistingFile, ValueHint = "<file>", Help = "Runs a script." },
                new OptionSpec { Name = "--port", Kind = OptionKind.Port, Help = "A port." },
                new OptionSpec { Name = "--dap", Kind = OptionKind.FlagOrPort, Help = "Debugger.", HostNotes = new Dictionary<string, string> { { "cli", "also on the console." } } },
                new OptionSpec { Name = "--tag", Kind = OptionKind.Text, Repeatable = true, Check = v => v.Contains(' ') ? "a tag has no spaces." : null, Help = "A tag." },
                new OptionSpec { Name = "--args", Kind = OptionKind.Text, ValueMayStartWithDashes = true, Help = "Machine switches." });
        }

        [Test]
        public void AFlag_IsReadByNameAndAlias_AndRefusesAValue()
        {
            Assert.That(Table().Parse(new[] { "-h" }).Has("--help"), Is.True);
            OptionResult r = Table().Parse(new[] { "--help=yes" });
            Assert.That(r.Has("--help"), Is.False);
            Assert.That(r.Problem, Does.Contain("--help takes no value"));
        }

        [Test]
        public void AValue_IsReadInBothForms()
        {
            Assert.That(Table().Parse(new[] { "--machine", "c64" }).Value("--machine"), Is.EqualTo("c64"));
            Assert.That(Table().Parse(new[] { "--machine=c64" }).Value("--machine"), Is.EqualTo("c64"));
        }

        [Test]
        public void AMissingValue_NamesTheOptionAndWhatItTakes()
        {
            OptionResult r = Table().Parse(new[] { "--machine", "--help" });
            Assert.That(r.Problems, Has.Count.EqualTo(1));
            Assert.That(r.Problems[0], Is.EqualTo("--machine needs a value: a machine id."));
            Assert.That(r.Has("--help"), Is.True, "the next option is still read");
            Assert.That(Table().Parse(new[] { "--count" }).Problem, Is.EqualTo("--count needs a value: a whole number from 1 to 9."));
        }

        [Test]
        public void AnInteger_IsHeldToItsRange()
        {
            Assert.That(Table().Parse(new[] { "--count=4" }).Integer("--count"), Is.EqualTo(4));
            OptionResult r = Table().Parse(new[] { "--count", "12" });
            Assert.That(r.Has("--count"), Is.False);
            Assert.That(r.Problem, Is.EqualTo("--count 12: '12' is not a whole number from 1 to 9."));
        }

        [Test]
        public void APercent_AcceptsASign_AndIsHeldToItsRange()
        {
            Assert.That(Table().Parse(new[] { "--speed", "150%" }).Integer("--speed"), Is.EqualTo(150));
            Assert.That(Table().Parse(new[] { "--speed=5000" }).Integer("--speed"), Is.EqualTo(1000));
            Assert.That(Table().Parse(new[] { "--speed=fast" }).Problem, Is.EqualTo("--speed=fast: 'fast' is not a percentage such as 50 or 200 (10-1000)."));
        }

        [Test]
        public void AChoice_IgnoresCase_AndListsTheWords()
        {
            Assert.That(Table().Parse(new[] { "--machine", "mac", "--model", "CX" }).Value("--model"), Is.EqualTo("cx"));
            Assert.That(Table().Parse(new[] { "--machine", "mac", "--model", "si" }).Problem, Is.EqualTo("--model si: 'si' is not one of ci, cx."));
        }

        [Test]
        public void AnOptionThatNeedsAnother_SaysWhatAndWhy()
        {
            Assert.That(Table().Parse(new[] { "--model", "ci" }).Problem, Is.EqualTo("--model needs --machine mac: only the Mac has models."));
        }

        [Test]
        public void AFile_MustExist()
        {
            string path = Path.GetTempFileName();
            try
            {
                Assert.That(Table().Parse(new[] { "--script", path }).Value("--script"), Is.EqualTo(path));
            }
            finally
            {
                File.Delete(path);
            }
            OptionResult missing = Table().Parse(new[] { "--script", path });
            Assert.That(missing.Problem, Does.StartWith("--script " + path + ": there is no such file"));
            Assert.That(missing.Value("--script"), Is.EqualTo(path), "the path asked for is kept, to show it");
            Assert.That(Table().Parse(new[] { "--count", "12" }).Has("--count"), Is.False, "any other wrong value is left out");
        }

        [Test]
        public void APort_IsChecked_AndAFlagOrPort_WorksBothWays()
        {
            Assert.That(Table().Parse(new[] { "--port", "4712" }).Integer("--port"), Is.EqualTo(4712));
            Assert.That(Table().Parse(new[] { "--port=0" }).Problem, Is.EqualTo("--port=0: '0' is not a TCP port number (1-65535)."));
            OptionResult alone = Table().Parse(new[] { "--dap", "rest" });
            Assert.That(alone.Has("--dap"), Is.True);
            Assert.That(alone.Value("--dap"), Is.Null);
            Assert.That(alone.Others, Is.EqualTo(new[] { "rest" }), "a bare --dap does not swallow the next argument");
            Assert.That(Table().Parse(new[] { "--dap=4800" }).Integer("--dap"), Is.EqualTo(4800));
            Assert.That(Table().Parse(new[] { "--dap=x" }).Problem, Is.EqualTo("--dap=x: 'x' is not a TCP port number (1-65535)."));
        }

        /// <summary>
        /// A port number written after a space counts as the port, as with '='; it used to be left over
        /// unused while the default port was taken (2026-12-10: '--mcp 46123' listened on 46000).
        /// </summary>
        [Test]
        public void AFlagOrPort_TakesANumberAfterASpace()
        {
            OptionResult spaced = Table().Parse(new[] { "--dap", "4800", "rest" });
            Assert.That(spaced.Integer("--dap"), Is.EqualTo(4800));
            Assert.That(spaced.Others, Is.EqualTo(new[] { "rest" }));
            Assert.That(Table().Parse(new[] { "--dap", "70000" }).Problem, Is.EqualTo("--dap=70000: '70000' is not a TCP port number (1-65535)."));
        }

        [Test]
        public void ACheck_AddsItsOwnText_AndRepeatsAreKept()
        {
            OptionResult r = Table().Parse(new[] { "--tag", "a", "--tag=b" });
            Assert.That(r.Values("--tag"), Is.EqualTo(new[] { "a", "b" }));
            Assert.That(Table().Parse(new[] { "--tag", "a b" }).Problem, Is.EqualTo("--tag a b: a tag has no spaces."));
        }

        [Test]
        public void UnknownArguments_AreKeptInOrder_NotProblems()
        {
            OptionResult r = Table().Parse(new[] { "--ram=64", "--machine", "c64", "-x", "--args", "--fast --slow" });
            Assert.That(r.Problems, Is.Empty);
            Assert.That(r.Others, Is.EqualTo(new[] { "--ram=64", "-x" }));
            Assert.That(r.Value("--args"), Is.EqualTo("--fast --slow"), "this option's value may start with dashes");
        }

        [Test]
        public void AnOptionDeclaredTwice_IsRefused()
        {
            Assert.Throws<System.ArgumentException>(() => Table().Add(new OptionSpec { Name = "--speed" }));
        }

        [Test]
        public void TheHelp_IsBuiltFromTheTable()
        {
            string cli = Table().HelpText("prog [options]", "cli", "prog-cli");
            string win = Table().HelpText("prog [options]", "win", "prog-win");
            Assert.That(cli, Does.StartWith("prog [options]\n"));
            Assert.That(cli, Does.Contain("  --help, -h"));
            Assert.That(cli, Does.Contain("  --speed <percent>"));
            Assert.That(cli, Does.Contain("  --dap[=<port>]"));
            Assert.That(cli, Does.Contain("'machine.create <id>'"), "the .ini line");
            Assert.That(cli, Does.Contain("prog-cli: also on the console."), "the program's own note");
            Assert.That(win, Does.Not.Contain("also on the console."));
            Assert.That(win, Does.Contain("prog-win: not read here."), "what it means where it is ignored");
            Assert.That(cli, Does.Not.Contain("not read here."));
            string[] lines = cli.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                Assert.That(lines[i].Length, Is.LessThanOrEqualTo(100), "line " + i + " is wrapped");
            }
        }
    }
}
