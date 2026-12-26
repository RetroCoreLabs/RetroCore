//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Symbols.Internal;
using RetroCore.Debugger.Symbols.Readers.Vice;
using NUnit.Framework;

namespace RetroCore.Debugger.Symbols.Tests.Readers.Vice
{
    /// <summary>
    /// Line-level parser tests for <see cref="ViceLabelReader.TryParseLine"/>.
    /// One test per documented input shape — locks in the grammar.
    /// </summary>
    [TestFixture]
    public class ViceLabelReaderLineTests
    {
        [TestCase("add_label C:$1000 .main",     "main",    0x1000u)]
        [TestCase("add_label $2000 .foo",        "foo",     0x2000u)]
        [TestCase("add_label  C:$abcd  .lower",  "lower",   0xABCDu)]
        [TestCase("ADD_LABEL C:$5000 .upper",    "upper",   0x5000u)]
        public void AddLabel_VariousForms_Parses(string line, string expectedName, uint expectedAddr)
        {
            Assert.That(ViceLabelReader.TryParseLine(line, out string name, out uint addr), Is.True);
            Assert.That(name, Is.EqualTo(expectedName));
            Assert.That(addr, Is.EqualTo(expectedAddr));
        }

        [TestCase("chrout = $ffd2",        "chrout",   0xFFD2u)]
        [TestCase("getin  = 0xffe4",       "getin",    0xFFE4u)]
        [TestCase("getin  = 0XFFE4",       "getin",    0xFFE4u)]
        [TestCase("zeropage = 0",          "zeropage", 0u)]
        [TestCase("stackpage = 256",       "stackpage", 256u)]
        [TestCase("  spaced   =   $abcd ", "spaced",   0xABCDu)]
        public void Equ_VariousForms_Parses(string line, string expectedName, uint expectedAddr)
        {
            Assert.That(ViceLabelReader.TryParseLine(line, out string name, out uint addr), Is.True);
            Assert.That(name, Is.EqualTo(expectedName));
            Assert.That(addr, Is.EqualTo(expectedAddr));
        }

        [TestCase("vector = $a000 ; cpu reset vector",            "vector", 0xA000u)]
        [TestCase("ioarea = 0xd000 // VIC-II / SID / CIA window",  "ioarea", 0xD000u)]
        public void Equ_TrailingComment_Stripped(string line, string expectedName, uint expectedAddr)
        {
            Assert.That(ViceLabelReader.TryParseLine(line, out string name, out uint addr), Is.True);
            Assert.That(name, Is.EqualTo(expectedName));
            Assert.That(addr, Is.EqualTo(expectedAddr));
        }

        [TestCase("")]
        [TestCase("   ")]
        [TestCase(";")]
        [TestCase("; this is a comment")]
        [TestCase("// also a comment")]
        [TestCase("   ; indented comment")]
        public void CommentOrBlank_Skipped(string line)
        {
            Assert.That(ViceLabelReader.TryParseLine(line, out _, out _), Is.False);
        }

        [TestCase("garbage_no_equals")]
        [TestCase("= no_name_before_equals")]
        [TestCase("name_only_after_equals =")]
        [TestCase("123name = $1000",       Description = "identifier may not start with a digit")]
        [TestCase("bad-name = $1000",      Description = "hyphen not allowed in identifier")]
        [TestCase("name = notanumber",     Description = "address must be parseable")]
        [TestCase("add_label",             Description = "add_label with no args")]
        [TestCase("add_label .nameonly",   Description = "add_label with no address")]
        public void Malformed_DoesNotThrow_AndReturnsFalse(string line)
        {
            Assert.DoesNotThrow(() => ViceLabelReader.TryParseLine(line, out _, out _));
            Assert.That(ViceLabelReader.TryParseLine(line, out _, out _), Is.False);
        }
    }

    /// <summary>
    /// End-to-end tests using the committed fixture
    /// <c>Fixtures/Vice/c64_basic.lbl</c>. Verifies the file is copied to
    /// the test output directory and that the loader handles a mixed-shape
    /// real-world input.
    /// </summary>
    [TestFixture]
    public class ViceLabelReaderFixtureTests
    {
        private const string FixturePath = "Fixtures/Vice/c64_basic.lbl";

        [Test]
        public void LoadFromFile_FixtureLoads_AllExpectedLabelsPresent()
        {
            FrozenSymbolTable table = ViceLabelReader.LoadFromFile(FixturePath);
            Assert.That(table.HasSymbols, Is.True);

            // add_label form
            Assert.That(table.TryResolveName("basic_start", out Abstractions.Symbols.SymbolEntry e1), Is.True);
            Assert.That(e1.Address, Is.EqualTo(0xA000u));
            Assert.That(table.TryResolveName("reset_vector", out Abstractions.Symbols.SymbolEntry rv), Is.True);
            Assert.That(rv.Address, Is.EqualTo(0xE394u));

            // Equ form, hex
            Assert.That(table.TryResolveName("chrout", out Abstractions.Symbols.SymbolEntry e2), Is.True);
            Assert.That(e2.Address, Is.EqualTo(0xFFD2u));

            // Equ form, 0x prefix
            Assert.That(table.TryResolveName("ioarea", out Abstractions.Symbols.SymbolEntry e3), Is.True);
            Assert.That(e3.Address, Is.EqualTo(0xD000u));

            // Equ form, decimal
            Assert.That(table.TryResolveName("zeropage", out Abstractions.Symbols.SymbolEntry e4), Is.True);
            Assert.That(e4.Address, Is.EqualTo(0u));

            // Garbage lines must not have produced entries.
            Assert.That(table.TryResolveName("garbage_no_equals", out _), Is.False);
        }

        [Test]
        public void LoadFromFile_AllEntriesAreLabelKind()
        {
            FrozenSymbolTable table = ViceLabelReader.LoadFromFile(FixturePath);
            // VICE format carries no kind info — everything should be Label.
            System.ReadOnlySpan<Abstractions.Symbols.SymbolEntry> all = table.Entries;
            for (int i = 0; i < all.Length; i++)
            {
                Assert.That(all[i].Kind, Is.EqualTo(Abstractions.Symbols.SymbolKind.Label), $"entry {i} ({all[i].Name})");
            }
        }
    }
}
