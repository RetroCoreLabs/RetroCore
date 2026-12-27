//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500.Assembler;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Tests assembling actual nd500-as example files
    /// Validates compatibility with real-world code
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Assembler")]
    [Category("RealFiles")]
    public class TestND500_RealFiles
    {
        /// <summary>
        /// Assemble actual add.s from pcc-nd500/examples/02-arithmetic
        /// This is the exact source from nd500-as examples
        /// </summary>
        [Test]
        public void Test_RealFile_Add()
        {
            // Exact content from pcc-nd500/examples/02-arithmetic/add.s
            var source = @".text
_add:
    w1 := b.20
    w1 + b.24
    ret
";

            var result = ND500FileAssembler.AssembleFile(source);

            // Should assemble successfully
            Assert.That(result.Success, Is.True,
                result.Errors.Count > 0 ? result.Errors[0].Message : "");

            // Should have label
            Assert.That(result.Symbols.ContainsKey("_add"), Is.True);
            Assert.That(result.Symbols["_add"], Is.EqualTo(0));

            // Should produce code
            Assert.That(result.TextSection.Length, Is.EqualTo(5),
                "add function should be 5 bytes");

            // Verify exact bytes match nd500-as output
            CollectionAssert.AreEqual(new byte[] { 0x0C, 0x45, 0x54, 0x46, 0x80 },
                result.TextSection,
                "Machine code should match nd500-as exactly");
        }

        /// <summary>
        /// Assemble multiply.s
        /// </summary>
        [Test]
        public void Test_RealFile_Multiply()
        {
            var source = @".text
_multiply:
    w1 := b.20
    w1 * b.24
    ret
";

            var result = ND500FileAssembler.AssembleFile(source);

            Assert.That(result.Success, Is.True,
                result.Errors.Count > 0 ? result.Errors[0].Message : "");

            Assert.That(result.Symbols.ContainsKey("_multiply"), Is.True);
            Assert.That(result.TextSection.Length, Is.GreaterThan(0));
        }

        /// <summary>
        /// Assemble hello.s
        /// </summary>
        [Test]
        public void Test_RealFile_Hello()
        {
            var source = @".text
_start:
    ret
";

            var result = ND500FileAssembler.AssembleFile(source);

            Assert.That(result.Success, Is.True);
            Assert.That(result.Symbols.ContainsKey("_start"), Is.True);

            // Just "ret" = 1 byte (0x80)
            CollectionAssert.AreEqual(new byte[] { 0x80 }, result.TextSection);
        }

        /// <summary>
        /// Assemble subset of math.s with key features
        /// </summary>
        [Test]
        public void Test_RealFile_MathSubset()
        {
            // Simplified version of math.s focusing on key language features
            var source = @"# Comment test
.data
LL0:
.text
_add:
	.set LFU1, 28
	w move $8,b.16
	w1 := b.20
	w1 + b.24
	go L12
L12:
	ret
_sub:
	.set LFU2, 28
	w move $8,b.16
	w1 := b.20
	w1 - b.24
	ret
.globl _add
.globl _sub
";

            var result = ND500FileAssembler.AssembleFile(source);

            // Debug output if it fails
            if (!result.Success)
            {
                foreach (var error in result.Errors)
                {
                    System.Console.WriteLine($"Error at line {error.Line}: {error.Message}");
                }
            }

            Assert.That(result.Success, Is.True,
                result.Errors.Count > 0 ? $"Line {result.Errors[0].Line}: {result.Errors[0].Message}" : "");

            // Verify symbols
            Assert.That(result.Symbols.ContainsKey("LFU1"), Is.True);
            Assert.That(result.Symbols["LFU1"], Is.EqualTo(28));
            Assert.That(result.Symbols.ContainsKey("LFU2"), Is.True);
            Assert.That(result.Symbols["LFU2"], Is.EqualTo(28));

            // Verify labels
            Assert.That(result.Symbols.ContainsKey("_add"), Is.True);
            Assert.That(result.Symbols.ContainsKey("_sub"), Is.True);
            Assert.That(result.Symbols.ContainsKey("L12"), Is.True);
            Assert.That(result.Symbols.ContainsKey("LL0"), Is.True);

            // Verify globals
            Assert.That(result.GlobalSymbols, Contains.Item("_add"));
            Assert.That(result.GlobalSymbols, Contains.Item("_sub"));

            // Verify code was generated
            Assert.That(result.TextSection.Length, Is.GreaterThan(0),
                "Should have generated text section");

            System.Console.WriteLine($"Text section: {result.TextSection.Length} bytes");
            System.Console.WriteLine($"Symbols collected: {result.Symbols.Count}");
            System.Console.WriteLine($"Labels: {string.Join(", ", result.Symbols.Keys)}");
        }

        /// <summary>
        /// Test that we can assemble a complete program with all features
        /// </summary>
        [Test]
        public void Test_CompleteProgram()
        {
            // Simplified test - symbols in .set must be literal values for now
            // Symbol expressions in operands will be enhanced later
            var source = @".text
.globl _main

.set STACKFRAME, 32

_main:
	w1 := $0
	w1 =: b.32
	ret

_helper:
	w1 := b.20
	w1 + $10
	ret
";

            var result = ND500FileAssembler.AssembleFile(source);

            if (!result.Success)
            {
                foreach (var error in result.Errors)
                {
                    System.Console.WriteLine($"Error at line {error.Line}: {error.Message}");
                }
            }

            Assert.That(result.Success, Is.True,
                result.Errors.Count > 0 ? $"Line {result.Errors[0].Line}: {result.Errors[0].Message}" : "");

            // Verify key features work
            Assert.That(result.Symbols.ContainsKey("STACKFRAME"), Is.True);
            Assert.That(result.Symbols["STACKFRAME"], Is.EqualTo(32));

            Assert.That(result.Symbols.ContainsKey("_main"), Is.True);
            Assert.That(result.Symbols.ContainsKey("_helper"), Is.True);

            Assert.That(result.GlobalSymbols, Contains.Item("_main"));

            Assert.That(result.TextSection.Length, Is.GreaterThan(0));

            System.Console.WriteLine($"\nAssembled complete program:");
            System.Console.WriteLine($"  Text section: {result.TextSection.Length} bytes");
            System.Console.WriteLine($"  Symbols: {result.Symbols.Count}");
            System.Console.WriteLine($"  Global symbols: {result.GlobalSymbols.Count}");
        }
    }
}
