//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: LoopdMetadataTests.cs
// PURPOSE: The ND-500 assembler's LOOPD: its last operand is a displacement that lies in the instruction itself.
// ============================================================================

using NUnit.Framework;
using RetroCore.CPU.ND500.Assembler;
using RetroCore.CPU.ND500.Assembler.Models;

namespace RetroCore.CPU.ND500.Tests.Assembler
{
    /// <summary>What the assembler's instruction list says about LOOPD, and the bytes it makes of one.</summary>
    [TestFixture]
    public class LoopdMetadataTests
    {
        /// <summary>The displacement, operand 2, is marked as lying in the instruction, one byte long.</summary>
        [Test]
        public void Check_LOOPD_DirectOperandMask()
        {
            var instruction = OpcodeTable.FindInstruction("LOOPD", RetroCore.CPU.ND500.Assembler.Models.DataType.BY, 0);
            Assert.That(instruction, Is.Not.Null, "LOOPD instruction not found");

            // Check that operand 2 is marked as direct
            Assert.That(instruction!.DirectOperandMask & 0x04, Is.Not.Zero,
                "DirectOperandMask bit 2 should be set for displacement operand");
            Assert.That(instruction.DirectOperandSizes.Length, Is.GreaterThanOrEqualTo(3),
                "DirectOperandSizes should have at least 3 entries");
            Assert.That(instruction.DirectOperandSizes[2], Is.EqualTo(1),
                "DirectOperandSizes[2] should be 1 for :B variant");
        }

        /// <summary>A displacement of -10 is the last of five bytes.</summary>
        [Test]
        public void Check_LOOPD_Encoding()
        {
            var parsed = ND500Parser.Parse("BY LOOPD I1,$0,$-10");
            var bytes = ND500Encoder.Encode(parsed);

            Assert.That(bytes.Length, Is.EqualTo(5), "LOOPD should encode to 5 bytes");
            Assert.That(bytes[4], Is.EqualTo(0xF6), "Displacement should be 0xF6 (-10)");
        }
    }
}
