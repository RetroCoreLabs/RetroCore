//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.ND500.Assembler;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Tests for symbol table support in ND-500 assembler
    /// Validates labels, .set directives, and symbol references
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Assembler")]
    [Category("Symbols")]
    public class TestND500_Assembler_Symbols
    {
        /// <summary>
        /// Test basic symbol usage - similar to .set LFU1, 28
        /// </summary>
        [Test]
        public void Test_Symbol_Basic()
        {
            var symbolTable = new Dictionary<string, ulong>
            {
                { "LFU1", 28 }
            };

            // ents $LFU1  (should use symbol value 28 = 0x1C)
            var parsed = ND500Parser.Parse("ents $LFU1");
            var bytes = ND500Encoder.Encode(parsed, symbolTable);

            Assert.That(bytes.Length, Is.GreaterThan(0));
            // The operand should encode the value 28
        }

        /// <summary>
        /// Test symbol in addressing mode - w move $8,b.16
        /// </summary>
        [Test]
        public void Test_Symbol_In_AddressingMode()
        {
            // w move $8,b.16  (no symbols)
            var result1 = ND500Assembler.AssembleSingleStatement("w move $8,b.16");
            Assert.That(result1.Success, Is.True);

            // Debug: print what we got
            System.Console.WriteLine($"Literal $8 bytes: {string.Join(" ", result1.Bytes.Select(b => $"0x{b:X2}"))}");

            // Now test with a symbol for the constant
            var symbolTable = new Dictionary<string, ulong>
            {
                { "MYCONST", 8 }
            };

            var parsed = ND500Parser.Parse("w move $MYCONST,b.16");
            var bytes = ND500Encoder.Encode(parsed, symbolTable);

            // Debug: print what we got
            System.Console.WriteLine($"Symbol $MYCONST bytes: {string.Join(" ", bytes.Select(b => $"0x{b:X2}"))}");

            // Should produce same bytes as literal $8
            CollectionAssert.AreEqual(result1.Bytes, bytes,
                "Symbol reference should produce same code as literal");
        }

        /// <summary>
        /// Test symbol arithmetic - b.20+LFU1 where LFU1=28
        /// </summary>
        [Test]
        public void Test_Symbol_Arithmetic()
        {
            var symbolTable = new Dictionary<string, ulong>
            {
                { "LFU1", 28 }
            };

            // b.20+LFU1 = b.20+28 = b.48
            var parsed = ND500Parser.Parse("w move $5,b.20+LFU1");
            var bytes = ND500Encoder.Encode(parsed, symbolTable);

            Assert.That(bytes.Length, Is.GreaterThan(0));

            // Compare with literal: w move $5,b.48
            var result2 = ND500Assembler.AssembleSingleStatement("w move $5,b.48");

            System.Console.WriteLine($"b.20+LFU1: {bytes.Length} bytes = {string.Join(" ", bytes.Select(b => $"0x{b:X2}"))}");
            System.Console.WriteLine($"b.48:      {result2.Bytes.Length} bytes = {string.Join(" ", result2.Bytes.Select(b => $"0x{b:X2}"))}");

            CollectionAssert.AreEqual(result2.Bytes, bytes,
                "b.20+LFU1 (where LFU1=28) should equal b.48");
        }

        /// <summary>
        /// Test label reference - go L12
        /// </summary>
        [Test]
        public void Test_Label_Reference()
        {
            var symbolTable = new Dictionary<string, ulong>
            {
                { "L12", 0x1000 }
            };

            var parsed = ND500Parser.Parse("go L12");
            var bytes = ND500Encoder.Encode(parsed, symbolTable);

            Assert.That(bytes.Length, Is.GreaterThan(0));
            // Should encode go with address 0x1000
        }

        /// <summary>
        /// Test multiple symbols in same instruction
        /// </summary>
        [Test]
        public void Test_Multiple_Symbols()
        {
            var symbolTable = new Dictionary<string, ulong>
            {
                { "BASE", 100 },
                { "OFFSET", 20 }
            };

            // Test expression with multiple symbols
            var parsed = ND500Parser.Parse("w1 := b.BASE+OFFSET");
            var bytes = ND500Encoder.Encode(parsed, symbolTable);

            Assert.That(bytes.Length, Is.GreaterThan(0));

            // Should equal b.120
            var result2 = ND500Assembler.AssembleSingleStatement("w1 := b.120");
            CollectionAssert.AreEqual(result2.Bytes, bytes);
        }

        /// <summary>
        /// Test undefined symbol handling
        /// </summary>
        [Test]
        public void Test_Undefined_Symbol_Error()
        {
            var symbolTable = new Dictionary<string, ulong>();

            var parsed = ND500Parser.Parse("go UNDEFINED");

            Assert.Throws<ArgumentException>(() =>
            {
                ND500Encoder.Encode(parsed, symbolTable);
            }, "Should throw exception for undefined symbol");
        }
    }
}
