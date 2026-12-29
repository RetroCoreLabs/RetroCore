//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using NUnit.Framework;

using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base.Help;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>
    /// The help of a machine: the marks in a shared text, the Markdown reader, the console text and the chapters.
    /// </summary>
    [TestFixture]
    public sealed class MachineHelpTests
    {
        /// <summary>GitHub shows the text between the marks; the program puts the machine's own there.</summary>
        [Test]
        public void Fields_TakeTheMachinesOwnText_AndKeepTheBackticks()
        {
            string text = MachineHelpMarks.Apply(
                "Start <!--=name-->Other<!--/--> with <!--=id-->`other`<!--/-->, <!--=rom-->`x.bin`<!--/--> in <!--=folder:Media/CD-->`y`<!--/-->.",
                typeof(FirstModel));

            Assert.That(text.Trim(), Is.EqualTo("Start First Model with `first`, `first.rom` in `Machines/Family/Media/CD`."));
        }

        /// <summary>A field nobody knows, or that the machine does not state, keeps the text GitHub shows.</summary>
        [Test]
        public void AnUnknownField_KeepsTheWrittenText()
        {
            Assert.That(MachineHelpMarks.Apply("<!--=nosuch-->as written<!--/-->", typeof(FirstModel)).Trim(), Is.EqualTo("as written"));
            Assert.That(MachineHelpMarks.Apply("<!--=rom-->`x.bin`<!--/-->", typeof(SecondModel)).Trim(), Is.EqualTo("`x.bin`"));
        }

        /// <summary>Lines and table rows for other machines are left out, and the marks themselves always are.</summary>
        [Test]
        public void OnlyMarks_KeepWhatIsForThisMachine()
        {
            const string Shared = "both\n<!--only: first, third-->\nfirst or third\n<!--end-->\n<!--only: second-->\nsecond\n<!--end-->\n"
                + "| a |\n|---|\n| one <!--only: first--> |\n| two <!--only: second--> |\nlast";

            Assert.That(MachineHelpMarks.Apply(Shared, typeof(FirstModel)), Does.Contain("first or third").And.Contain("| one ").And.Not.Contain("second").And.Not.Contain("two").And.EndWith("last\n"));
            Assert.That(MachineHelpMarks.Apply(Shared, typeof(SecondModel)), Does.Contain("\nsecond\n").And.Contain("| two ").And.Not.Contain("first").And.EndWith("last\n"));
        }

        /// <summary>A code block is copied by the user, so nothing in it is a mark.</summary>
        [Test]
        public void TheRomMark_IsReplacedByTheListFromTheMetadata()
        {
            const string text = "before\n\n<!--=roms-->\nwhat GitHub shows\n<!--/-->\n\nafter";
            string own = MachineHelpMarks.Apply(text, typeof(FirstModel));
            Assert.Multiple(() =>
            {
                Assert.That(own, Does.Contain("`first.rom` or `other.rom`").And.Contain("1,024 bytes").And.Contain("MD5 `abc`"));
                Assert.That(own, Does.Contain("Tested with: 2,048 bytes, MD5 `def`"));
                Assert.That(own, Does.Contain("before").And.Contain("after").And.Not.Contain("GitHub").And.Not.Contain("<!--"));
                Assert.That(MachineHelpMarks.Apply(text, typeof(SecondModel)), Does.Contain("what GitHub shows").And.Not.Contain("<!--"));
            });
        }

        [Test]
        public void MarksInACodeBlock_AreLeftAlone()
        {
            const string Code = "```\n<!--only: second-->\n<!--=name-->x<!--/-->\n```\n";
            Assert.That(MachineHelpMarks.Apply(Code, typeof(FirstModel)), Does.StartWith(Code));
        }

        /// <summary>Every kind of block the help uses, in one page.</summary>
        [Test]
        public void Reader_ReadsEveryKindOfBlock()
        {
            IReadOnlyList<HelpBlock> blocks = HelpMarkdownReader.Read(
                "# Page\n\nA line\nthat goes on.\n\n- one\n  more of one\n  - inside\n2. second\n\n```\n a  b\n\nc\n```\n\n| H1 | H2 |\n|---|:--|\n| x \\| y | `z` |\n\n<!-- a note -->\nend");

            Assert.That(Kinds(blocks), Is.EqualTo("Heading Paragraph ListItem ListItem ListItem Code Table Paragraph"));
            Assert.That(HelpConsoleText.PlainText(blocks[1].Text), Is.EqualTo("A line that goes on."));
            Assert.That(HelpConsoleText.PlainText(blocks[2].Text), Is.EqualTo("one more of one"));
            Assert.That(blocks[3].Level, Is.EqualTo(1), "the list inside");
            Assert.That(blocks[4].Number, Is.EqualTo("2."));
            Assert.That(blocks[5].Code, Is.EqualTo(" a  b\n\nc"), "code keeps its spaces and empty lines");
            Assert.That(blocks[6].Rows, Has.Count.EqualTo(2), "the line of dashes is not a row");
            Assert.That(HelpConsoleText.PlainText(blocks[6].Rows[1][0]), Is.EqualTo("x | y"));
        }

        /// <summary>The marks inside a text.</summary>
        [Test]
        public void Reader_ReadsBoldItalicCodeLinksAndPictures()
        {
            IReadOnlyList<HelpInline> text = HelpMarkdownReader.ReadInlines("a **b** *c* `d*e*` [f](install.md) ![g](https://h) 2 * 3 * 4 \\*i\\*");

            List<string> pieces = new List<string>();
            for (int i = 0; i < text.Count; i++) pieces.Add(text[i].Kind + ":" + text[i].Text + (text[i].Target.Length > 0 ? ">" + text[i].Target : string.Empty));
            Assert.That(pieces, Is.EqualTo(new[]
            {
                "Text:a ", "Bold:b", "Text: ", "Italic:c", "Text: ", "Code:d*e*", "Text: ", "Link:f>install.md", "Text: ", "Picture:g>https://h", "Text: 2 * 3 * 4 *i*",
            }));
        }

        /// <summary>The console text fits 80 columns, tables too, and says how to follow a link.</summary>
        [Test]
        public void ConsoleText_FitsTheTerminal_AndTellsWhereLinksLead()
        {
            string words = string.Join(" ", new string[60]).Replace(" ", "word ", StringComparison.Ordinal);
            IReadOnlyList<string> lines = HelpConsoleText.Write(HelpMarkdownReader.Read(
                "# Page\n\n" + words + "\n\n- " + words + "\n\n| A | B | C |\n|---|---|---|\n| short | " + words + " | " + words + " |\n\n[Install](install.md) and [site](https://example.org/x)."));

            for (int i = 0; i < lines.Count; i++) Assert.That(lines[i].Length, Is.LessThanOrEqualTo(HelpConsoleText.Width), lines[i]);
            Assert.That(lines[^1], Is.EqualTo("Install (machine.help install) and site (https://example.org/x)."));
            Assert.That(lines[0] + lines[1], Is.EqualTo("Page===="));

            // The machine whose help is read need not be the one that runs, so the command names it.
            lines = HelpConsoleText.Write(HelpMarkdownReader.Read("[Install](install.md)"), "sun4m-lx");
            Assert.That(lines[0], Is.EqualTo("Install (machine.help sun4m-lx install)"));
        }

        /// <summary>A link leads to a chapter by its file name, wherever the file lies.</summary>
        /// <param name="target">The link.</param>
        /// <param name="key">The chapter's key, or null for none.</param>
        [TestCase("install.md", "install")]
        [TestCase("../../Help/Sparcstation/install.md#the-cd", "install")]
        [TestCase("https://example.org/install.md", null)]
        [TestCase("#the-cd", null)]
        [TestCase("README.md", null)]
        public void ChapterLinks_AreKnownByTheirFileName(string target, string? key)
        {
            Assert.That(MachineHelpChapters.FromLink(target)?.Key, Is.EqualTo(key));
        }

        /// <summary>The name of a heading in a link is GitHub's.</summary>
        [Test]
        public void Anchors_AreTheOnesGitHubMakes()
        {
            Assert.That(HelpAnchor.Of("3. Make it start from the disk"), Is.EqualTo("3-make-it-start-from-the-disk"));
            Assert.That(HelpAnchor.Of("The settings memory (NVRAM)"), Is.EqualTo("the-settings-memory-nvram"));
        }

        /// <summary>A machine with no written help still says what it is and which files it needs.</summary>
        [Test]
        public void AMachineWithoutFiles_HasTheGeneratedChapters()
        {
            MachineHelp help = new MachineHelp(typeof(FirstModel));

            Assert.That(help.Chapters, Is.EqualTo(new[] { MachineHelpChapters.About, MachineHelpChapters.Reference }));
            Assert.That(help.ToPlainText(MachineHelpChapters.About), Does.Contain("First Model").And.Contain("The first of two."));
            string reference = help.ToPlainText(MachineHelpChapters.Reference);
            Assert.That(reference, Does.Contain("first.rom or other.rom").And.Contain("1,024").And.Match(@"MD5\s+abc"));
            Assert.That(reference, Does.Contain("Machines/Family/ROMs").And.Contain("Machines/Family/Media/HardDisks"));
            Assert.That(MachineHelpText.Has(typeof(FirstModel)), Is.False);
        }

        private static string Kinds(IReadOnlyList<HelpBlock> blocks)
        {
            string kinds = string.Empty;
            for (int i = 0; i < blocks.Count; i++) kinds += (i == 0 ? string.Empty : " ") + blocks[i].Kind;
            return kinds;
        }

        [Machine(Id = "first", DisplayName = "First Model", FolderName = "Family", Description = "The first of two.")]
        [MachineRom("boot", Files = new[] { "first.rom", "other.rom" }, Sizes = new[] { 1024 }, Md5 = new[] { "abc" }, Description = "Boot ROM.")]
        [MachineRom("card", Files = new[] { "card.rom" }, Required = false, TestedSize = 2048, TestedMd5 = "def", Description = "Card ROM.")]
        [MediaDirectory(MachineMediaType.Firmware, "ROMs", "Boot ROMs")]
        [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "Disk images")]
        private sealed class FirstModel
        {
        }

        [Machine(Id = "second", DisplayName = "Second Model", FolderName = "Family")]
        private sealed class SecondModel
        {
        }
    }
}
