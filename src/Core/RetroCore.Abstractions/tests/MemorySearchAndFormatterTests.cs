//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Diagnostics;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Pins the shared "find in memory" and dump-number formatting every front end uses.
    /// </summary>
    [TestFixture]
    public class MemorySearchAndFormatterTests
    {
        private static byte[] Ram()
        {
            byte[] ram = new byte[0x10000];
            ram[0x1234] = 0xDE;
            ram[0x1235] = 0xAD;
            ram[0x2004] = 0xDE;
            ram[0x2005] = 0xAD;
            string word = "HELLO";
            for (int i = 0; i < word.Length; i++) ram[0x0F00 + i] = (byte)word[i];
            return ram;
        }

        [Test]
        public void HexPatternsAcceptPairsWithOrWithoutSeparators()
        {
            byte[]? a = MemorySearch.TryParsePattern("DE AD", asText: false, out string e1);
            byte[]? b = MemorySearch.TryParsePattern("0xdead", asText: false, out string e2);
            byte[]? c = MemorySearch.TryParsePattern("de,ad", asText: false, out string e3);
            Assert.That(e1 + e2 + e3, Is.Empty);
            Assert.That(a, Is.EqualTo(new byte[] { 0xDE, 0xAD }));
            Assert.That(b, Is.EqualTo(a));
            Assert.That(c, Is.EqualTo(a));
        }

        [Test]
        public void BadHexIsExplained()
        {
            Assert.That(MemorySearch.TryParsePattern("XYZ", asText: false, out string e1), Is.Null);
            Assert.That(e1, Does.Contain("not a hex digit"));
            Assert.That(MemorySearch.TryParsePattern("ABC", asText: false, out string e2), Is.Null);
            Assert.That(e2, Does.Contain("even number"));
            Assert.That(MemorySearch.TryParsePattern("", asText: false, out string e3), Is.Null);
            Assert.That(e3, Does.Contain("Type something"));
        }

        [Test]
        public void TextPatternsAreAsciiBytes()
        {
            byte[]? p = MemorySearch.TryParsePattern("HI", asText: true, out string error);
            Assert.That(error, Is.Empty);
            Assert.That(p, Is.EqualTo(new byte[] { 0x48, 0x49 }));
            Assert.That(MemorySearch.TryParsePattern("Ā", asText: true, out string e2), Is.Null);
            Assert.That(e2, Does.Contain("0..255"));
        }

        [Test]
        public void FindForwardReturnsTheLowestHit_AndBackwardTheHighest()
        {
            byte[] ram = Ram();
            DebugByteReader read = a => ram[a & 0xFFFF];
            byte[] pattern = { 0xDE, 0xAD };

            Assert.That(MemorySearch.Find(read, pattern, 0x0000, 0xFFFF, forward: true), Is.EqualTo(0x1234));
            Assert.That(MemorySearch.Find(read, pattern, 0x1235, 0xFFFF, forward: true), Is.EqualTo(0x2004));
            Assert.That(MemorySearch.Find(read, pattern, 0x0000, 0xFFFF, forward: false), Is.EqualTo(0x2004));
            Assert.That(MemorySearch.Find(read, pattern, 0x0000, 0x2003, forward: false), Is.EqualTo(0x1234));
            Assert.That(MemorySearch.Find(read, pattern, 0x3000, 0xFFFF, forward: true), Is.EqualTo(-1));
            Assert.That(MemorySearch.Find(read, new byte[] { 0x48, 0x45, 0x4C, 0x4C, 0x4F }, 0, 0xFFFF, forward: true), Is.EqualTo(0x0F00));
        }

        [Test]
        public void FindHandlesSpansSmallerThanThePattern()
        {
            byte[] ram = Ram();
            DebugByteReader read = a => ram[a & 0xFFFF];
            Assert.That(MemorySearch.Find(read, new byte[] { 0xDE, 0xAD }, 0x1234, 0x1234, forward: true), Is.EqualTo(-1), "one byte of span cannot hold two bytes");
            Assert.That(MemorySearch.Find(read, new byte[] { 0xDE, 0xAD }, 0x1234, 0x1235, forward: true), Is.EqualTo(0x1234), "exactly the pattern's length is enough");
            Assert.That(MemorySearch.Find(read, new byte[0], 0, 0xFFFF, forward: true), Is.EqualTo(-1));
        }

        [Test]
        public void FormatterPadsToTheWidthTheBaseNeeds()
        {
            Assert.That(MemoryDumpFormatter.FormatUnit(0xFF, 8, NumberBase.Hex), Is.EqualTo("FF"));
            Assert.That(MemoryDumpFormatter.FormatUnit(0xFF, 8, NumberBase.Octal), Is.EqualTo("377"));
            Assert.That(MemoryDumpFormatter.FormatUnit(8, 8, NumberBase.Octal), Is.EqualTo("010"));
            Assert.That(MemoryDumpFormatter.FormatUnit(0xFF, 8, NumberBase.Decimal), Is.EqualTo("255"));
            Assert.That(MemoryDumpFormatter.FormatUnit(8, 8, NumberBase.Decimal), Is.EqualTo("008"));
            Assert.That(MemoryDumpFormatter.FormatUnit(0x200, 16, NumberBase.Octal), Is.EqualTo("001000"));
            Assert.That(MemoryDumpFormatter.FormatUnit(0x200, 16, NumberBase.Decimal), Is.EqualTo("00512"));
            Assert.That(MemoryDumpFormatter.FormatUnit(0x200, 16, NumberBase.Hex), Is.EqualTo("0200"));
            Assert.That(MemoryDumpFormatter.FormatUnit(1, 32, NumberBase.Decimal), Is.EqualTo("0000000001"));
        }

        [Test]
        public void DeclaredPresentationMapsToABase()
        {
            Assert.That(MemoryDumpFormatter.FromDeclaredPresentation("Octal"), Is.EqualTo(NumberBase.Octal));
            Assert.That(MemoryDumpFormatter.FromDeclaredPresentation("decimal"), Is.EqualTo(NumberBase.Decimal));
            Assert.That(MemoryDumpFormatter.FromDeclaredPresentation("CmbHex"), Is.EqualTo(NumberBase.Hex));
            Assert.That(MemoryDumpFormatter.FromDeclaredPresentation(null), Is.EqualTo(NumberBase.Hex));
        }

        [Test]
        public void JoinBytesHonoursByteOrder()
        {
            byte[] bytes = { 0x34, 0x12 };
            Assert.That(MemoryDumpFormatter.JoinBytes(bytes, bigEndian: false), Is.EqualTo(0x1234UL));
            Assert.That(MemoryDumpFormatter.JoinBytes(bytes, bigEndian: true), Is.EqualTo(0x3412UL));
        }
    }
}
