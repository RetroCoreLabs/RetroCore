//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Parsing;
using NUnit.Framework;

namespace RetroCore.Commands.Tests
{
    [TestFixture]
    public sealed class ParserTests
    {
        private readonly CommandTextParser _parser = new CommandTextParser();

        [Test]
        public void Empty_Line_Produces_No_Tokens()
        {
            ParsedLine p = _parser.Parse(string.Empty);
            Assert.That(p.Tokens, Has.Count.EqualTo(0));
            Assert.That(p.IsValid, Is.True);
        }

        [Test]
        public void Single_Word_Parses_As_Word_Token()
        {
            ParsedLine p = _parser.Parse("mount");
            Assert.That(p.Tokens, Has.Count.EqualTo(1));
            Assert.That(p.Tokens[0].Kind, Is.EqualTo(TokenKind.Word));
            Assert.That(p.Tokens[0].Text, Is.EqualTo("mount"));
        }

        [Test]
        public void Multiple_Words_Parse_In_Order()
        {
            ParsedLine p = _parser.Parse("mount list scsi0");
            Assert.That(p.Tokens, Has.Count.EqualTo(3));
            Assert.That(p.Tokens[0].Text, Is.EqualTo("mount"));
            Assert.That(p.Tokens[1].Text, Is.EqualTo("list"));
            Assert.That(p.Tokens[2].Text, Is.EqualTo("scsi0"));
        }

        [Test]
        public void Quoted_String_Preserves_Whitespace()
        {
            ParsedLine p = _parser.Parse("echo \"hello world\"");
            Assert.That(p.Tokens, Has.Count.EqualTo(2));
            Assert.That(p.Tokens[1].IsQuoted, Is.True);
            Assert.That(p.Tokens[1].Text, Is.EqualTo("hello world"));
        }

        [Test]
        public void Escaped_Quote_In_Quoted_String()
        {
            ParsedLine p = _parser.Parse("echo \"a\\\"b\"");
            Assert.That(p.Tokens, Has.Count.EqualTo(2));
            Assert.That(p.Tokens[1].Text, Is.EqualTo("a\"b"));
        }

        [Test]
        public void Unterminated_Quoted_String_Reports_Error()
        {
            ParsedLine p = _parser.Parse("echo \"unterminated");
            Assert.That(p.IsValid, Is.False);
            Assert.That(p.ParseError, Does.Contain("Unterminated"));
        }

        [Test]
        public void Comment_Terminates_Line()
        {
            ParsedLine p = _parser.Parse("echo hello # this is a comment");
            Assert.That(p.Tokens, Has.Count.EqualTo(2));
            Assert.That(p.Tokens[0].Text, Is.EqualTo("echo"));
            Assert.That(p.Tokens[1].Text, Is.EqualTo("hello"));
        }

        [Test]
        public void Comment_Inside_Quotes_Is_Preserved()
        {
            ParsedLine p = _parser.Parse("echo \"a # b\"");
            Assert.That(p.Tokens, Has.Count.EqualTo(2));
            Assert.That(p.Tokens[1].Text, Is.EqualTo("a # b"));
        }

        [Test]
        public void Long_Option_Without_Value()
        {
            ParsedLine p = _parser.Parse("mount --readonly");
            Assert.That(p.Tokens, Has.Count.EqualTo(2));
            Assert.That(p.Tokens[1].Kind, Is.EqualTo(TokenKind.OptionLong));
            Assert.That(p.Tokens[1].Text, Is.EqualTo("readonly"));
        }

        [Test]
        public void Long_Option_With_Equals_Value()
        {
            ParsedLine p = _parser.Parse("mount --timeout=30");
            Assert.That(p.Tokens, Has.Count.EqualTo(3));
            Assert.That(p.Tokens[1].Kind, Is.EqualTo(TokenKind.OptionLong));
            Assert.That(p.Tokens[1].Text, Is.EqualTo("timeout"));
            Assert.That(p.Tokens[2].Kind, Is.EqualTo(TokenKind.Assignment));
            Assert.That(p.Tokens[2].Text, Is.EqualTo("30"));
        }

        [Test]
        public void Long_Option_With_Quoted_Value_Drops_The_Quotes_And_Keeps_Spaces()
        {
            ParsedLine p = _parser.Parse(@"log.file --path=""C:\My Logs\cpu.log"" --level=2");
            Assert.That(p.ParseError, Is.Null);
            Assert.That(p.Tokens, Has.Count.EqualTo(5));
            Assert.That(p.Tokens[1].Text, Is.EqualTo("path"));
            Assert.That(p.Tokens[2].Kind, Is.EqualTo(TokenKind.Assignment));
            Assert.That(p.Tokens[2].Text, Is.EqualTo(@"C:\My Logs\cpu.log"));
            Assert.That(p.Tokens[2].IsQuoted, Is.True);
            Assert.That(p.Tokens[3].Text, Is.EqualTo("level"));
            Assert.That(p.Tokens[4].Text, Is.EqualTo("2"));
        }

        [Test]
        public void Long_Option_With_Quoted_Value_Holding_Options_Is_One_Value()
        {
            ParsedLine p = _parser.Parse("machine.switch pc --args=\"--cdrom=true --ram=16\"");
            Assert.That(p.Tokens, Has.Count.EqualTo(4));
            Assert.That(p.Tokens[3].Text, Is.EqualTo("--cdrom=true --ram=16"));
        }

        [Test]
        public void Short_Option_With_Quoted_Value_Drops_The_Quotes()
        {
            ParsedLine p = _parser.Parse("mount -p=\"a b\"");
            Assert.That(p.Tokens, Has.Count.EqualTo(3));
            Assert.That(p.Tokens[1].Kind, Is.EqualTo(TokenKind.OptionShort));
            Assert.That(p.Tokens[2].Text, Is.EqualTo("a b"));
        }

        [Test]
        public void Option_With_Unterminated_Quoted_Value_Is_A_Parse_Error()
        {
            ParsedLine p = _parser.Parse(@"log.file --path=""C:\x");
            Assert.That(p.ParseError, Is.Not.Null);
        }

        [Test]
        public void Short_Option_Parsed_Correctly()
        {
            ParsedLine p = _parser.Parse("mount -r");
            Assert.That(p.Tokens, Has.Count.EqualTo(2));
            Assert.That(p.Tokens[1].Kind, Is.EqualTo(TokenKind.OptionShort));
            Assert.That(p.Tokens[1].Text, Is.EqualTo("r"));
        }

        [Test]
        public void Negative_Number_Is_Not_Option()
        {
            ParsedLine p = _parser.Parse("add -3 5");
            Assert.That(p.Tokens, Has.Count.EqualTo(3));
            Assert.That(p.Tokens[1].Kind, Is.EqualTo(TokenKind.Word));
            Assert.That(p.Tokens[1].Text, Is.EqualTo("-3"));
        }
    }
}
