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
    /// Tests for full file assembly with labels and directives
    /// Based on actual nd500-as example files
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Assembler")]
    [Category("FileAssembler")]
    public class TestND500_FileAssembler
    {
        /// <summary>
        /// Test assembling add.s from pcc-nd500/examples/02-arithmetic
        /// </summary>
        [Test]
        public void Test_Assemble_AddFunction()
        {
            var source = @"
.text
_add:
	w1 := b.20
	w1 + b.24
	ret
";

            var result = ND500FileAssembler.AssembleFile(source);

            Assert.That(result.Success, Is.True,
                result.Errors.Count > 0 ? result.Errors[0].Message : "");

            // Verify label was collected
            Assert.That(result.Symbols.ContainsKey("_add"), Is.True);
            Assert.That(result.Symbols["_add"], Is.EqualTo(0), "_add should be at address 0");

            // Verify code was assembled
            Assert.That(result.TextSection.Length, Is.GreaterThan(0));

            // Should be 5 bytes: 0x0C 0x45 (w1 := b.20), 0x54 0x46 (w1 + b.24), 0x80 (ret)
            CollectionAssert.AreEqual(new byte[] { 0x0C, 0x45, 0x54, 0x46, 0x80 }, result.TextSection);
        }

        /// <summary>
        /// Test .set directive
        /// </summary>
        [Test]
        public void Test_SetDirective()
        {
            var source = @"
.text
.set LFU1, 28
_start:
	ents $LFU1
	ret
";

            var result = ND500FileAssembler.AssembleFile(source);

            Assert.That(result.Success, Is.True,
                result.Errors.Count > 0 ? result.Errors[0].Message : "");

            // Verify symbol was defined
            Assert.That(result.Symbols.ContainsKey("LFU1"), Is.True);
            Assert.That(result.Symbols["LFU1"], Is.EqualTo(28));

            // Verify label
            Assert.That(result.Symbols.ContainsKey("_start"), Is.True);

            // Code should use the symbol value
            Assert.That(result.TextSection.Length, Is.GreaterThan(0));
        }

        /// <summary>
        /// Test multiple labels and jumps
        /// </summary>
        [Test]
        public void Test_LabelsAndJumps()
        {
            var source = @"
.text
_start:
	w1 := $42
	go L1
L1:
	w1 + $10
	ret
";

            var result = ND500FileAssembler.AssembleFile(source);

            Assert.That(result.Success, Is.True,
                result.Errors.Count > 0 ? result.Errors[0].Message : "");

            // Verify all labels collected
            Assert.That(result.Symbols.ContainsKey("_start"), Is.True);
            Assert.That(result.Symbols.ContainsKey("L1"), Is.True);

            // _start at address 0
            Assert.That(result.Symbols["_start"], Is.EqualTo(0));

            // L1 should be after first two instructions
            Assert.That(result.Symbols["L1"], Is.GreaterThan(0));
        }

        /// <summary>
        /// Test .globl directive
        /// </summary>
        [Test]
        public void Test_GloblDirective()
        {
            var source = @"
.text
.globl _main
.globl _add
_main:
	w1 := $5
	ret
_add:
	w1 + $7
	ret
";

            var result = ND500FileAssembler.AssembleFile(source);

            Assert.That(result.Success, Is.True);

            // Verify global symbols marked
            Assert.That(result.GlobalSymbols, Contains.Item("_main"));
            Assert.That(result.GlobalSymbols, Contains.Item("_add"));

            // Verify labels exist
            Assert.That(result.Symbols.ContainsKey("_main"), Is.True);
            Assert.That(result.Symbols.ContainsKey("_add"), Is.True);
        }

        /// <summary>
        /// Test .data section
        /// </summary>
        [Test]
        public void Test_DataSection()
        {
            var source = @"
.data
LL0:
.text
_start:
	ret
";

            var result = ND500FileAssembler.AssembleFile(source);

            Assert.That(result.Success, Is.True);

            // LL0 should be in data section at address 0
            Assert.That(result.Symbols.ContainsKey("LL0"), Is.True);
        }

        /// <summary>
        /// Test label on same line as instruction
        /// </summary>
        [Test]
        public void Test_LabelWithInstruction()
        {
            var source = @"
.text
_start:	w1 := $42
	ret
";

            var result = ND500FileAssembler.AssembleFile(source);

            Assert.That(result.Success, Is.True,
                result.Errors.Count > 0 ? result.Errors[0].Message : "");

            Assert.That(result.Symbols.ContainsKey("_start"), Is.True);
            Assert.That(result.TextSection.Length, Is.GreaterThan(0));
        }

        /// <summary>
        /// Test complex program from math.s structure
        /// </summary>
        [Test]
        public void Test_ComplexProgram()
        {
            var source = @"
.data
LL0:
.text
_add:
	.set LFU1, 28
	w1 := b.20
	w1 + b.24
	go L12
L12:
	ret
_sub:
	.set LFU2, 28
	w1 := b.20
	w1 - b.24
	ret
";

            var result = ND500FileAssembler.AssembleFile(source);

            Assert.That(result.Success, Is.True,
                result.Errors.Count > 0 ? result.Errors[0].Message : "");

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

            // _add at address 0
            Assert.That(result.Symbols["_add"], Is.EqualTo(0));

            // _sub should be after _add function
            Assert.That(result.Symbols["_sub"], Is.GreaterThan(result.Symbols["_add"]));
        }

        /// <summary>
        /// Test error handling - undefined label
        /// </summary>
        [Test]
        public void Test_UndefinedLabel()
        {
            var source = @"
.text
_start:
	go UNDEFINED
	ret
";

            var result = ND500FileAssembler.AssembleFile(source);

            // Should fail with undefined symbol error
            Assert.That(result.Success, Is.False);
            Assert.That(result.Errors.Count, Is.GreaterThan(0));
            Assert.That(result.Errors[0].Message, Does.Contain("Undefined symbol"));
        }

        /// <summary>
        /// Test error handling - undefined symbol in regular operand (non-direct)
        /// </summary>
        [Test]
        public void Test_UndefinedSymbolInOperand()
        {
            var source = @"
.text
_start:
	w1 := $UNDEFINED
	ret
";

            var result = ND500FileAssembler.AssembleFile(source);

            // Should fail with undefined symbol error
            Assert.That(result.Success, Is.False);
            Assert.That(result.Errors.Count, Is.GreaterThan(0));
            Assert.That(result.Errors[0].Message, Does.Contain("Undefined symbol"));
        }

        /// <summary>
        /// Test empty file
        /// </summary>
        [Test]
        public void Test_EmptyFile()
        {
            var source = "";

            var result = ND500FileAssembler.AssembleFile(source);

            Assert.That(result.Success, Is.True);
            Assert.That(result.TextSection.Length, Is.EqualTo(0));
        }

        /// <summary>
        /// Test comments are ignored
        /// </summary>
        [Test]
        public void Test_CommentsIgnored()
        {
            var source = @"
# This is a comment
.text
_start:  # Label comment
	w1 := $42  # Instruction comment
	ret
# End comment
";

            var result = ND500FileAssembler.AssembleFile(source);

            Assert.That(result.Success, Is.True);
            Assert.That(result.Symbols.ContainsKey("_start"), Is.True);
            Assert.That(result.TextSection.Length, Is.GreaterThan(0));
        }
    }
}
