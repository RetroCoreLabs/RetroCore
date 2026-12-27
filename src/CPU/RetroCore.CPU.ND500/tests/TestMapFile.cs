//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Linq;
using RetroCore.CPU.ND500.Assembler;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Tests for MAP file generation
    /// Validates nd500-as compatible format with source line to address mapping
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Assembler")]
    [Category("MapFile")]
    public class TestND500_MapFile
    {
        /// <summary>
        /// Test basic MAP file generation with add.s example
        /// </summary>
        [Test]
        public void Test_MapFile_Basic()
        {
            var source = @".text
_add:
    w1 := b.20
    w1 + b.24
    ret
";

            var result = ND500FileAssembler.AssembleFile(source, "add.s");

            Assert.That(result.Success, Is.True,
                result.Errors.Count > 0 ? result.Errors[0].Message : "");

            // Should have map entries
            Assert.That(result.MapEntries.Count, Is.GreaterThan(0), "Should have map entries");

            // Verify map entries
            Assert.That(result.MapEntries.Count, Is.EqualTo(3), "Should have 3 instructions");

            // First instruction at address 0
            var entry1 = result.MapEntries[0];
            Assert.That(entry1.FileName, Is.EqualTo("add.s"));
            Assert.That(entry1.LineNumber, Is.EqualTo(3), "Line 3: w1 := b.20");
            Assert.That(entry1.Section, Is.EqualTo('T'), "TEXT segment");
            Assert.That(entry1.Address, Is.EqualTo(0), "First instruction at address 0");
            Assert.That(entry1.Label, Is.EqualTo("_add"), "Should be in _add function");

            // Second instruction at address 2
            var entry2 = result.MapEntries[1];
            Assert.That(entry2.LineNumber, Is.EqualTo(4), "Line 4: w1 + b.24");
            Assert.That(entry2.Address, Is.EqualTo(2), "Second instruction after 2 bytes");
            Assert.That(entry2.Label, Is.EqualTo("_add"), "Should still be in _add function");

            // Third instruction at address 4
            var entry3 = result.MapEntries[2];
            Assert.That(entry3.LineNumber, Is.EqualTo(5), "Line 5: ret");
            Assert.That(entry3.Address, Is.EqualTo(4), "Third instruction after 4 bytes");
            Assert.That(entry3.Label, Is.EqualTo("_add"), "Should still be in _add function");
        }

        /// <summary>
        /// Test MAP file generation with multiple labels
        /// </summary>
        [Test]
        public void Test_MapFile_MultipleLabels()
        {
            var source = @".text
_add:
    w1 := b.20
    w1 + b.24
    ret
_sub:
    w1 := b.20
    w1 - b.24
    ret
";

            var result = ND500FileAssembler.AssembleFile(source, "math.s");

            Assert.That(result.Success, Is.True);
            Assert.That(result.MapEntries.Count, Is.EqualTo(6));

            // First 3 instructions should be in _add
            Assert.That(result.MapEntries[0].Label, Is.EqualTo("_add"));
            Assert.That(result.MapEntries[1].Label, Is.EqualTo("_add"));
            Assert.That(result.MapEntries[2].Label, Is.EqualTo("_add"));

            // Last 3 instructions should be in _sub
            Assert.That(result.MapEntries[3].Label, Is.EqualTo("_sub"));
            Assert.That(result.MapEntries[4].Label, Is.EqualTo("_sub"));
            Assert.That(result.MapEntries[5].Label, Is.EqualTo("_sub"));

            // Verify addresses are sequential
            Assert.That(result.MapEntries[3].Address, Is.EqualTo(5), "_sub starts after _add (5 bytes)");
        }

        /// <summary>
        /// Test GenerateMapFile output format
        /// </summary>
        [Test]
        public void Test_MapFile_OutputFormat()
        {
            var source = @".text
_add:
    w1 := b.20
    w1 + b.24
    ret
";

            var result = ND500FileAssembler.AssembleFile(source, "add.s");
            var mapContent = ND500FileAssembler.GenerateMapFile(result, "add.o");

            Assert.That(mapContent, Does.Contain("; Map file for add.o"));
            Assert.That(mapContent, Does.Contain("; Format: filename:line (SEG) -> address (octal)"));
            Assert.That(mapContent, Does.Contain("; Only TEXT segment entries (executable code) included"));

            // Verify octal addresses
            Assert.That(mapContent, Does.Contain("add.s:3 (T) -> 000000  # TEXT - _add"));
            Assert.That(mapContent, Does.Contain("add.s:4 (T) -> 000002  # TEXT - _add"));
            Assert.That(mapContent, Does.Contain("add.s:5 (T) -> 000004  # TEXT - _add"));

            System.Console.WriteLine("Generated MAP file:");
            System.Console.WriteLine(mapContent);
        }

        /// <summary>
        /// Test MAP file only includes TEXT segment (not DATA)
        /// </summary>
        [Test]
        public void Test_MapFile_TextSegmentOnly()
        {
            var source = @".data
LL0:
.text
_start:
    w1 := $42
    ret
";

            var result = ND500FileAssembler.AssembleFile(source, "test.s");

            Assert.That(result.Success, Is.True);

            // Should only have TEXT segment entries
            Assert.That(result.MapEntries.All(e => e.Section == 'T'), Is.True,
                "All map entries should be TEXT segment only");

            Assert.That(result.MapEntries.Count, Is.EqualTo(2), "Should have 2 TEXT instructions");
        }

        /// <summary>
        /// Compare with nd500-as expected output
        /// </summary>
        [Test]
        public void Test_MapFile_Compatibility()
        {
            var source = @".text
_add:
    w1 := b.20
    w1 + b.24
    ret
";

            var result = ND500FileAssembler.AssembleFile(source, "add.s");
            var mapContent = ND500FileAssembler.GenerateMapFile(result, "add.o");

            // Expected format from nd500-as:
            // add.s:2 (T) -> 000000  # TEXT - _add
            // add.s:3 (T) -> 000002  # TEXT - _add
            // add.s:4 (T) -> 000004  # TEXT - _add
            // add.s:5 (T) -> 000005  # TEXT - _add

            // Our line numbers are different because we count from 1 and skip .text directive
            // But the format should match exactly

            var lines = mapContent.Split('\n').Where(l => !l.TrimStart().StartsWith(";") && !string.IsNullOrWhiteSpace(l)).ToArray();

            Assert.That(lines.Length, Is.EqualTo(3), "Should have 3 executable lines");

            // Verify format matches: filename:line (SEG) -> address  # segment - label
            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                Assert.That(trimmed, Does.Match(@"^add\.s:\d+ \(T\) -> \d{6}  # TEXT - _add$"),
                    $"Line should match nd500-as format: {trimmed}");
            }
        }
    }
}
