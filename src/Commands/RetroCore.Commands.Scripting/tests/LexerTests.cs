//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Scripting.Interpreter;
using NUnit.Framework;

namespace RetroCore.Commands.Scripting.Tests
{
    [TestFixture]
    public sealed class LexerTests
    {
        [Test]
        public void Blank_Is_None()
        {
            Assert.That(ScriptLexer.Classify("", 1).Directive, Is.EqualTo(ScriptDirective.None));
            Assert.That(ScriptLexer.Classify("   ", 1).Directive, Is.EqualTo(ScriptDirective.None));
        }

        [Test]
        public void Hash_Comment_Is_None()
        {
            Assert.That(ScriptLexer.Classify("# a comment", 1).Directive, Is.EqualTo(ScriptDirective.None));
        }

        [Test]
        public void At_Is_Echo()
        {
            ScriptLine line = ScriptLexer.Classify("@hello", 1);
            Assert.That(line.Directive, Is.EqualTo(ScriptDirective.Echo));
            Assert.That(line.Argument, Is.EqualTo("hello"));
        }

        [Test]
        public void Label_With_Colon_Suffix()
        {
            ScriptLine line = ScriptLexer.Classify("MyLabel:", 1);
            Assert.That(line.Directive, Is.EqualTo(ScriptDirective.Label));
            Assert.That(line.Argument, Is.EqualTo("MyLabel"));
        }

        [Test]
        public void Label_Keyword_Form()
        {
            ScriptLine line = ScriptLexer.Classify("LABEL foo:", 1);
            Assert.That(line.Directive, Is.EqualTo(ScriptDirective.Label));
            Assert.That(line.Argument, Is.EqualTo("foo"));
        }

        [Test]
        public void Goto_Keyword()
        {
            ScriptLine line = ScriptLexer.Classify("GOTO loop", 1);
            Assert.That(line.Directive, Is.EqualTo(ScriptDirective.Goto));
            Assert.That(line.Argument, Is.EqualTo("loop"));
        }

        [Test]
        public void Menu_Keywords()
        {
            Assert.That(ScriptLexer.Classify("MENUSTART title;1;30", 1).Directive, Is.EqualTo(ScriptDirective.MenuStart));
            Assert.That(ScriptLexer.Classify("MENUCHOICE 1;lbl;desc", 1).Directive, Is.EqualTo(ScriptDirective.MenuChoice));
            Assert.That(ScriptLexer.Classify("MENUEND", 1).Directive, Is.EqualTo(ScriptDirective.MenuEnd));
            Assert.That(ScriptLexer.Classify("SHOWMENU foo", 1).Directive, Is.EqualTo(ScriptDirective.ShowMenu));
            Assert.That(ScriptLexer.Classify("MENU foo", 1).Directive, Is.EqualTo(ScriptDirective.ShowMenu));
        }

        [Test]
        public void Command_Falls_Through_To_Command()
        {
            ScriptLine line = ScriptLexer.Classify("mount list scsi0", 1);
            Assert.That(line.Directive, Is.EqualTo(ScriptDirective.Command));
        }

        [Test]
        public void Case_Insensitive_Keywords()
        {
            Assert.That(ScriptLexer.Classify("goto foo", 1).Directive, Is.EqualTo(ScriptDirective.Goto));
            Assert.That(ScriptLexer.Classify("Goto foo", 1).Directive, Is.EqualTo(ScriptDirective.Goto));
        }
    }
}
