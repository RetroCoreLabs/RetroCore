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
    /// Integration tests that assemble complete programs
    /// Validates multi-statement assembly and program flow
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Assembler")]
    [Category("Integration")]
    public class TestND500_Assembler_Integration
    {
        /// <summary>
        /// Test assembling the add.s example from nd500-as
        /// This is a complete function: load two values, add them, return
        /// </summary>
        [Test]
        public void Test_Complete_Add_Function()
        {
            // This is from pcc-nd500/examples/02-arithmetic/add.s
            var statements = new[]
            {
                "w1 := b.20",   // Load first argument
				"w1 + b.24",    // Add second argument to w1
				"ret"           // Return (result in w1)
			};

            var results = ND500Assembler.AssembleStatements(statements);

            // Verify all statements assembled successfully
            Assert.That(results.Length, Is.EqualTo(3), "Should assemble 3 statements");

            foreach (var result in results)
            {
                Assert.That(result.Success, Is.True,
                    $"Statement '{result.Assembly}' failed: {(result.Errors.Count > 0 ? result.Errors[0].Message : "")}");
            }

            // Verify expected machine code for each statement
            // From nd500-as actual output
            CollectionAssert.AreEqual(new byte[] { 0x0C, 0x45 }, results[0].Bytes,
                "w1 := b.20 should produce 0x0C 0x45");

            CollectionAssert.AreEqual(new byte[] { 0x54, 0x46 }, results[1].Bytes,
                "w1 + b.24 should produce 0x54 0x46");

            CollectionAssert.AreEqual(new byte[] { 0x80 }, results[2].Bytes,
                "ret should produce 0x80");

            // Verify total program size
            var totalBytes = results.SelectMany(r => r.Bytes).ToArray();
            Assert.That(totalBytes.Length, Is.EqualTo(5),
                "Complete add function should be 5 bytes");
        }

        /// <summary>
        /// Test assembling the multiply.s example
        /// Tests multiply instruction and program structure
        /// </summary>
        [Test]
        public void Test_Complete_Multiply_Function()
        {
            var statements = new[]
            {
                "w1 := b.20",   // Load first argument
				"w1 * b.24",    // Multiply by second argument
				"ret"           // Return (result in w1)
			};

            var results = ND500Assembler.AssembleStatements(statements);

            Assert.That(results.Length, Is.EqualTo(3));

            foreach (var result in results)
            {
                Assert.That(result.Success, Is.True);
            }

            // Verify machine code
            CollectionAssert.AreEqual(new byte[] { 0x0C, 0x45 }, results[0].Bytes);
            CollectionAssert.AreEqual(new byte[] { 0x6C, 0x46 }, results[1].Bytes,
                "w1 * b.24 should produce 0x6C 0x46");
            CollectionAssert.AreEqual(new byte[] { 0x80 }, results[2].Bytes);
        }

        /// <summary>
        /// Test mixed instruction types in a single program
        /// Validates that different instruction categories work together
        /// </summary>
        [Test]
        public void Test_Mixed_Instructions()
        {
            var statements = new[]
            {
                "w1 := $42",        // Constant load
				"w2 := b.20",       // Local load
				"w1 + r2",          // Register addition
				"w1 neg",           // Unary operation
				"w1 =: b.24",       // Store result
				"ret"               // Return
			};

            var results = ND500Assembler.AssembleStatements(statements);

            Assert.That(results.Length, Is.EqualTo(6));

            // Verify all assembled
            foreach (var result in results)
            {
                Assert.That(result.Success, Is.True,
                    $"Failed: {result.Assembly}");
            }

            // Verify we got non-empty machine code for each
            foreach (var result in results)
            {
                Assert.That(result.Bytes.Length, Is.GreaterThan(0),
                    $"Statement '{result.Assembly}' produced no bytes");
            }
        }

        /// <summary>
        /// Test error handling in multi-statement assembly
        /// Verifies that errors are properly reported and don't crash
        /// </summary>
        [Test]
        public void Test_Error_Handling_Multiple_Statements()
        {
            var statements = new[]
            {
                "w1 := $42",           // Valid
				"INVALIDOPCODE",       // Invalid
				"w1 + b.20",           // Valid
				"w2 BADMNEMONIC r1"    // Invalid
			};

            var results = ND500Assembler.AssembleStatements(statements);

            Assert.That(results.Length, Is.EqualTo(4));

            // First should succeed
            Assert.That(results[0].Success, Is.True);

            // Second should fail
            Assert.That(results[1].Success, Is.False);
            Assert.That(results[1].Errors.Count, Is.GreaterThan(0));

            // Third should succeed
            Assert.That(results[2].Success, Is.True);

            // Fourth should fail
            Assert.That(results[3].Success, Is.False);
        }

        /// <summary>
        /// Test that empty/whitespace lines are handled gracefully
        /// </summary>
        [Test]
        public void Test_Empty_Lines_Handling()
        {
            var statements = new[]
            {
                "w1 := $42",
                "",                // Empty
				"   ",             // Whitespace only
				"w1 + $10",
                "\t\t",            // Tabs only
				"ret"
            };

            var results = ND500Assembler.AssembleStatements(statements);

            // Should get 3 results (empty lines skipped)
            Assert.That(results.Length, Is.EqualTo(3));

            Assert.That(results[0].Assembly, Is.EqualTo("w1 := $42"));
            Assert.That(results[1].Assembly, Is.EqualTo("w1 + $10"));
            Assert.That(results[2].Assembly, Is.EqualTo("ret"));
        }
    }
}
