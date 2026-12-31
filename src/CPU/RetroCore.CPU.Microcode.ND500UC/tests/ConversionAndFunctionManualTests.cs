//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// Conversions, sums of products, powers and mathematical functions against ND-05.009.4, sections 11.19, 11.20, chapter 12, 15.2 and 15.3. The answers are worked out by hand and not
    /// taken from either processor.
    /// </summary>
    /// <remarks>
    /// A short constant is a number from -32 to 31, so 3F is -1, and as a floating operand it is converted (table 13). The functions are only asked for answers that are exact.
    /// D FCONV cuts the lower half off, but the microprogram adds 1 to its last bit first (002756B, 002757B), so a lower half of all ones gives one more.
    /// </remarks>
    [TestFixture]
    public class ConversionAndFunctionManualTests
    {
        /// <summary>
        /// One instruction with the source in the second register and the result in the first, with the status bits all 0 and all 1 before it. The integer and the floating registers hold
        /// the same bits, and the instruction takes those of its data type.
        /// </summary>
        /// <param name="name">
        /// The name of the instruction, for the report.
        /// </param>
        /// <param name="code">
        /// The bytes of the instruction.
        /// </param>
        /// <param name="before">
        /// The first register and its lower half, the second register and its lower half.
        /// </param>
        /// <param name="kind">
        /// The register of the result: I integer, F floating and D 64-bit floating.
        /// </param>
        /// <param name="result">
        /// The result and the lower half of a 64-bit result.
        /// </param>
        /// <param name="flags">
        /// The status bits that are set afterwards, of Z, C, S and O.
        /// </param>
        [TestCase("BI BYCONV", "FD 44 D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBCC01, 0x0 }, 'I', new uint[] { 0x1, 0x0 }, "")]
        [TestCase("BI BYCONV", "FD 44 D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBCCFE, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("BI HCONV", "FD 45 D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBCC01, 0x0 }, 'I', new uint[] { 0x1, 0x0 }, "")]
        [TestCase("BI HCONV", "FD 45 D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBCCFE, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("BI WCONV", "FD 46 D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBCC01, 0x0 }, 'I', new uint[] { 0x1, 0x0 }, "")]
        [TestCase("BI WCONV", "FD 46 D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBCCFE, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("BI FCONV", "FD 47 D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBCC01, 0x0 }, 'F', new uint[] { 0x40400000, 0x0 }, "")]
        [TestCase("BI FCONV", "FD 47 D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBCCFE, 0x0 }, 'F', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("BI DCONV", "FD 48 D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBCC01, 0x0 }, 'D', new uint[] { 0x40400000, 0x0 }, "")]
        [TestCase("BI DCONV", "FD 48 D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBCCFE, 0x0 }, 'D', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("BY BICONV", "FD 49 D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBCC80, 0x0 }, 'I', new uint[] { 0x1, 0x0 }, "")]
        [TestCase("BY BICONV", "FD 49 D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBCC00, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("BY HCONV", "FD 4A D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBCC80, 0x0 }, 'I', new uint[] { 0xFF80, 0x0 }, "S")]
        [TestCase("BY HCONV", "FD 4A D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBCC7F, 0x0 }, 'I', new uint[] { 0x7F, 0x0 }, "")]
        [TestCase("BY HCONV", "FD 4A D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBCC00, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("BY WCONV", "FD 4B D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBCC80, 0x0 }, 'I', new uint[] { 0xFFFFFF80, 0x0 }, "S")]
        [TestCase("BY WCONV", "FD 4B D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBCC7F, 0x0 }, 'I', new uint[] { 0x7F, 0x0 }, "")]
        [TestCase("BY WCONV", "FD 4B D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBCC00, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("BY FCONV", "FD 4C D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBCC80, 0x0 }, 'F', new uint[] { 0xC2000000, 0x0 }, "S")]
        [TestCase("BY FCONV", "FD 4C D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBCC01, 0x0 }, 'F', new uint[] { 0x40400000, 0x0 }, "")]
        [TestCase("BY FCONV", "FD 4C D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBCC00, 0x0 }, 'F', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("BY DCONV", "FD 4D D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBCC80, 0x0 }, 'D', new uint[] { 0xC2000000, 0x0 }, "S")]
        [TestCase("BY DCONV", "FD 4D D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBCC01, 0x0 }, 'D', new uint[] { 0x40400000, 0x0 }, "")]
        [TestCase("BY DCONV", "FD 4D D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBCC00, 0x0 }, 'D', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("H BICONV", "FD 4E D1 D0", new uint[] { 0x11223344, 0x0, 0xAABB8000, 0x0 }, 'I', new uint[] { 0x1, 0x0 }, "")]
        [TestCase("H BICONV", "FD 4E D1 D0", new uint[] { 0x11223344, 0x0, 0xAABB0000, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("H BYCONV", "FD 4F D1 D0", new uint[] { 0x11223344, 0x0, 0xAABB007F, 0x0 }, 'I', new uint[] { 0x7F, 0x0 }, "")]
        [TestCase("H BYCONV", "FD 4F D1 D0", new uint[] { 0x11223344, 0x0, 0xAABBFF80, 0x0 }, 'I', new uint[] { 0x80, 0x0 }, "S")]
        [TestCase("H BYCONV", "FD 4F D1 D0", new uint[] { 0x11223344, 0x0, 0xAABB0180, 0x0 }, 'I', new uint[] { 0x80, 0x0 }, "SO")]
        [TestCase("H BYCONV", "FD 4F D1 D0", new uint[] { 0x11223344, 0x0, 0xAABB0080, 0x0 }, 'I', new uint[] { 0x80, 0x0 }, "SO")]
        [TestCase("H BYCONV", "FD 4F D1 D0", new uint[] { 0x11223344, 0x0, 0xAABB0000, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("H WCONV", "FD 50 D1 D0", new uint[] { 0x11223344, 0x0, 0xAABB8000, 0x0 }, 'I', new uint[] { 0xFFFF8000, 0x0 }, "S")]
        [TestCase("H WCONV", "FD 50 D1 D0", new uint[] { 0x11223344, 0x0, 0xAABB7FFF, 0x0 }, 'I', new uint[] { 0x7FFF, 0x0 }, "")]
        [TestCase("H WCONV", "FD 50 D1 D0", new uint[] { 0x11223344, 0x0, 0xAABB0000, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("H FCONV", "FD 51 D1 D0", new uint[] { 0x11223344, 0x0, 0xAABB8000, 0x0 }, 'F', new uint[] { 0xC4000000, 0x0 }, "S")]
        [TestCase("H FCONV", "FD 51 D1 D0", new uint[] { 0x11223344, 0x0, 0xAABB0003, 0x0 }, 'F', new uint[] { 0x40A00000, 0x0 }, "")]
        [TestCase("H DCONV", "FD 52 D1 D0", new uint[] { 0x11223344, 0x0, 0xAABB8000, 0x0 }, 'D', new uint[] { 0xC4000000, 0x0 }, "S")]
        [TestCase("H DCONV", "FD 52 D1 D0", new uint[] { 0x11223344, 0x0, 0xAABB0003, 0x0 }, 'D', new uint[] { 0x40A00000, 0x0 }, "")]
        [TestCase("W BICONV", "FD 53 D1 D0", new uint[] { 0x11223344, 0x0, 0x80000000, 0x0 }, 'I', new uint[] { 0x1, 0x0 }, "")]
        [TestCase("W BICONV", "FD 53 D1 D0", new uint[] { 0x11223344, 0x0, 0x100, 0x0 }, 'I', new uint[] { 0x1, 0x0 }, "")]
        [TestCase("W BICONV", "FD 53 D1 D0", new uint[] { 0x11223344, 0x0, 0x0, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("W BYCONV", "FD 54 D1 D0", new uint[] { 0x11223344, 0x0, 0xFFFFFF80, 0x0 }, 'I', new uint[] { 0x80, 0x0 }, "S")]
        [TestCase("W BYCONV", "FD 54 D1 D0", new uint[] { 0x11223344, 0x0, 0x100, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "ZO")]
        [TestCase("W BYCONV", "FD 54 D1 D0", new uint[] { 0x11223344, 0x0, 0x7F, 0x0 }, 'I', new uint[] { 0x7F, 0x0 }, "")]
        [TestCase("W HCONV", "FD 55 D1 D0", new uint[] { 0x11223344, 0x0, 0xFFFF8000, 0x0 }, 'I', new uint[] { 0x8000, 0x0 }, "S")]
        [TestCase("W HCONV", "FD 55 D1 D0", new uint[] { 0x11223344, 0x0, 0x10000, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "ZO")]
        [TestCase("W HCONV", "FD 55 D1 D0", new uint[] { 0x11223344, 0x0, 0x7FFF, 0x0 }, 'I', new uint[] { 0x7FFF, 0x0 }, "")]
        [TestCase("W FCONV", "FD 56 D1 D0", new uint[] { 0x11223344, 0x0, 0xFFFFFFFF, 0x0 }, 'F', new uint[] { 0xC0400000, 0x0 }, "S")]
        [TestCase("W FCONV", "FD 56 D1 D0", new uint[] { 0x11223344, 0x0, 0x3, 0x0 }, 'F', new uint[] { 0x40A00000, 0x0 }, "")]
        [TestCase("W FCONV", "FD 56 D1 D0", new uint[] { 0x11223344, 0x0, 0x0, 0x0 }, 'F', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("W FCONV", "FD 56 D1 D0", new uint[] { 0x11223344, 0x0, 0x7FFFFFFF, 0x0 }, 'F', new uint[] { 0x47FFFFFF, 0x0 }, "")]
        [TestCase("W DCONV", "FD 57 D1 D0", new uint[] { 0x11223344, 0x0, 0xFFFFFFFF, 0x0 }, 'D', new uint[] { 0xC0400000, 0x0 }, "S")]
        [TestCase("W DCONV", "FD 57 D1 D0", new uint[] { 0x11223344, 0x0, 0x0, 0x0 }, 'D', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("W DCONV", "FD 57 D1 D0", new uint[] { 0x11223344, 0x0, 0x7FFFFFFF, 0x0 }, 'D', new uint[] { 0x47FFFFFF, 0xFF000000 }, "")]
        [TestCase("F BICONV", "FD 58 D1 D0", new uint[] { 0x11223344, 0x0, 0x40000000, 0x0 }, 'I', new uint[] { 0x1, 0x0 }, "")]
        [TestCase("F BICONV", "FD 58 D1 D0", new uint[] { 0x11223344, 0x0, 0x0, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("F BYCONV", "FD 59 D1 D0", new uint[] { 0x11223344, 0x0, 0x40700000, 0x0 }, 'I', new uint[] { 0x1, 0x0 }, "")]
        [TestCase("F BYCONV", "FD 59 D1 D0", new uint[] { 0x11223344, 0x0, 0xC0700000, 0x0 }, 'I', new uint[] { 0xFF, 0x0 }, "S")]
        [TestCase("F BYCONV", "FD 59 D1 D0", new uint[] { 0x11223344, 0x0, 0xC2000000, 0x0 }, 'I', new uint[] { 0x80, 0x0 }, "S")]
        [TestCase("F BYCONV", "FD 59 D1 D0", new uint[] { 0x11223344, 0x0, 0x40000000, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("F HCONV", "FD 5A D1 D0", new uint[] { 0x11223344, 0x0, 0x40700000, 0x0 }, 'I', new uint[] { 0x1, 0x0 }, "")]
        [TestCase("F HCONV", "FD 5A D1 D0", new uint[] { 0x11223344, 0x0, 0xC0700000, 0x0 }, 'I', new uint[] { 0xFFFF, 0x0 }, "S")]
        [TestCase("F HCONV", "FD 5A D1 D0", new uint[] { 0x11223344, 0x0, 0xC4000000, 0x0 }, 'I', new uint[] { 0x8000, 0x0 }, "S")]
        [TestCase("F HCONV", "FD 5A D1 D0", new uint[] { 0x11223344, 0x0, 0x40000000, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("F WCONV", "FD 5B D1 D0", new uint[] { 0x11223344, 0x0, 0x40700000, 0x0 }, 'I', new uint[] { 0x1, 0x0 }, "")]
        [TestCase("F WCONV", "FD 5B D1 D0", new uint[] { 0x11223344, 0x0, 0xC0700000, 0x0 }, 'I', new uint[] { 0xFFFFFFFF, 0x0 }, "S")]
        [TestCase("F WCONV", "FD 5B D1 D0", new uint[] { 0x11223344, 0x0, 0xC8000000, 0x0 }, 'I', new uint[] { 0x80000000, 0x0 }, "S")]
        [TestCase("F WCONV", "FD 5B D1 D0", new uint[] { 0x11223344, 0x0, 0x40000000, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("D BICONV", "FD 5D D1 D0", new uint[] { 0x11223344, 0x0, 0x40000000, 0x0 }, 'I', new uint[] { 0x1, 0x0 }, "")]
        [TestCase("D BICONV", "FD 5D D1 D0", new uint[] { 0x11223344, 0x0, 0x0, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("D BYCONV", "FD 5E D1 D0", new uint[] { 0x11223344, 0x0, 0x40700000, 0xFFFFFFFF }, 'I', new uint[] { 0x1, 0x0 }, "")]
        [TestCase("D BYCONV", "FD 5E D1 D0", new uint[] { 0x11223344, 0x0, 0xC0700000, 0xFFFFFFFF }, 'I', new uint[] { 0xFF, 0x0 }, "S")]
        [TestCase("D BYCONV", "FD 5E D1 D0", new uint[] { 0x11223344, 0x0, 0xC2000000, 0x0 }, 'I', new uint[] { 0x80, 0x0 }, "S")]
        [TestCase("D BYCONV", "FD 5E D1 D0", new uint[] { 0x11223344, 0x0, 0x40000000, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("D HCONV", "FD 5F D1 D0", new uint[] { 0x11223344, 0x0, 0x40700000, 0xFFFFFFFF }, 'I', new uint[] { 0x1, 0x0 }, "")]
        [TestCase("D HCONV", "FD 5F D1 D0", new uint[] { 0x11223344, 0x0, 0xC0700000, 0xFFFFFFFF }, 'I', new uint[] { 0xFFFF, 0x0 }, "S")]
        [TestCase("D HCONV", "FD 5F D1 D0", new uint[] { 0x11223344, 0x0, 0xC4000000, 0x0 }, 'I', new uint[] { 0x8000, 0x0 }, "S")]
        [TestCase("D HCONV", "FD 5F D1 D0", new uint[] { 0x11223344, 0x0, 0x40000000, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("D WCONV", "FD 60 D1 D0", new uint[] { 0x11223344, 0x0, 0x40700000, 0xFFFFFFFF }, 'I', new uint[] { 0x1, 0x0 }, "")]
        [TestCase("D WCONV", "FD 60 D1 D0", new uint[] { 0x11223344, 0x0, 0xC0700000, 0xFFFFFFFF }, 'I', new uint[] { 0xFFFFFFFF, 0x0 }, "S")]
        [TestCase("D WCONV", "FD 60 D1 D0", new uint[] { 0x11223344, 0x0, 0xC8000000, 0x0 }, 'I', new uint[] { 0x80000000, 0x0 }, "S")]
        [TestCase("D WCONV", "FD 60 D1 D0", new uint[] { 0x11223344, 0x0, 0x40000000, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("F DCONV", "FD 5C D1 D0", new uint[] { 0x11223344, 0x0, 0x40600000, 0xFFFFFFFF }, 'D', new uint[] { 0x40600000, 0x0 }, "")]
        [TestCase("F DCONV", "FD 5C D1 D0", new uint[] { 0x11223344, 0x0, 0xC0400000, 0x0 }, 'D', new uint[] { 0xC0400000, 0x0 }, "S")]
        [TestCase("F DCONV", "FD 5C D1 D0", new uint[] { 0x11223344, 0x0, 0x0, 0x0 }, 'D', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("D FCONV", "FD 61 D1 D0", new uint[] { 0x11223344, 0x0, 0x40400000, 0xFFFFFFFE }, 'F', new uint[] { 0x40400000, 0x0 }, "")]
        [TestCase("D FCONV", "FD 61 D1 D0", new uint[] { 0x11223344, 0x0, 0x40400000, 0xFFFFFFFF }, 'F', new uint[] { 0x40400001, 0x0 }, "")]
        [TestCase("D FCONV", "FD 61 D1 D0", new uint[] { 0x11223344, 0x0, 0xC0400000, 0x0 }, 'F', new uint[] { 0xC0400000, 0x0 }, "S")]
        [TestCase("D FCONV", "FD 61 D1 D0", new uint[] { 0x11223344, 0x0, 0x0, 0x0 }, 'F', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("F BYCONR", "FE 70 D1 D0", new uint[] { 0x11223344, 0x0, 0x40700000, 0x0 }, 'I', new uint[] { 0x2, 0x0 }, "")]
        [TestCase("F BYCONR", "FE 70 D1 D0", new uint[] { 0x11223344, 0x0, 0xC0700000, 0x0 }, 'I', new uint[] { 0xFE, 0x0 }, "S")]
        [TestCase("F BYCONR", "FE 70 D1 D0", new uint[] { 0x11223344, 0x0, 0x3FC00000, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("F BYCONR", "FE 70 D1 D0", new uint[] { 0x11223344, 0x0, 0x40400000, 0x0 }, 'I', new uint[] { 0x1, 0x0 }, "")]
        [TestCase("F HCONR", "FE 72 D1 D0", new uint[] { 0x11223344, 0x0, 0x40700000, 0x0 }, 'I', new uint[] { 0x2, 0x0 }, "")]
        [TestCase("F HCONR", "FE 72 D1 D0", new uint[] { 0x11223344, 0x0, 0xC0700000, 0x0 }, 'I', new uint[] { 0xFFFE, 0x0 }, "S")]
        [TestCase("F HCONR", "FE 72 D1 D0", new uint[] { 0x11223344, 0x0, 0x3FC00000, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("F HCONR", "FE 72 D1 D0", new uint[] { 0x11223344, 0x0, 0x40400000, 0x0 }, 'I', new uint[] { 0x1, 0x0 }, "")]
        [TestCase("F WCONR", "FE 74 D1 D0", new uint[] { 0x11223344, 0x0, 0x40700000, 0x0 }, 'I', new uint[] { 0x2, 0x0 }, "")]
        [TestCase("F WCONR", "FE 74 D1 D0", new uint[] { 0x11223344, 0x0, 0xC0700000, 0x0 }, 'I', new uint[] { 0xFFFFFFFE, 0x0 }, "S")]
        [TestCase("F WCONR", "FE 74 D1 D0", new uint[] { 0x11223344, 0x0, 0x3FC00000, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("F WCONR", "FE 74 D1 D0", new uint[] { 0x11223344, 0x0, 0x40400000, 0x0 }, 'I', new uint[] { 0x1, 0x0 }, "")]
        [TestCase("D BYCONR", "FE 71 D1 D0", new uint[] { 0x11223344, 0x0, 0x40700000, 0x0 }, 'I', new uint[] { 0x2, 0x0 }, "")]
        [TestCase("D BYCONR", "FE 71 D1 D0", new uint[] { 0x11223344, 0x0, 0xC0700000, 0x0 }, 'I', new uint[] { 0xFE, 0x0 }, "S")]
        [TestCase("D BYCONR", "FE 71 D1 D0", new uint[] { 0x11223344, 0x0, 0x3FC00000, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("D BYCONR", "FE 71 D1 D0", new uint[] { 0x11223344, 0x0, 0x40400000, 0x0 }, 'I', new uint[] { 0x1, 0x0 }, "")]
        [TestCase("D HCONR", "FE 73 D1 D0", new uint[] { 0x11223344, 0x0, 0x40700000, 0x0 }, 'I', new uint[] { 0x2, 0x0 }, "")]
        [TestCase("D HCONR", "FE 73 D1 D0", new uint[] { 0x11223344, 0x0, 0xC0700000, 0x0 }, 'I', new uint[] { 0xFFFE, 0x0 }, "S")]
        [TestCase("D HCONR", "FE 73 D1 D0", new uint[] { 0x11223344, 0x0, 0x3FC00000, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("D HCONR", "FE 73 D1 D0", new uint[] { 0x11223344, 0x0, 0x40400000, 0x0 }, 'I', new uint[] { 0x1, 0x0 }, "")]
        [TestCase("D WCONR", "FE 75 D1 D0", new uint[] { 0x11223344, 0x0, 0x40700000, 0x0 }, 'I', new uint[] { 0x2, 0x0 }, "")]
        [TestCase("D WCONR", "FE 75 D1 D0", new uint[] { 0x11223344, 0x0, 0xC0700000, 0x0 }, 'I', new uint[] { 0xFFFFFFFE, 0x0 }, "S")]
        [TestCase("D WCONR", "FE 75 D1 D0", new uint[] { 0x11223344, 0x0, 0x3FC00000, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("D WCONR", "FE 75 D1 D0", new uint[] { 0x11223344, 0x0, 0x40400000, 0x0 }, 'I', new uint[] { 0x1, 0x0 }, "")]
        [TestCase("W FCONR", "FE 83 D1 D0", new uint[] { 0x11223344, 0x0, 0x7FFFFFFF, 0x0 }, 'F', new uint[] { 0x48000000, 0x0 }, "")]
        [TestCase("W FCONR", "FE 83 D1 D0", new uint[] { 0x11223344, 0x0, 0xFFFFFFFF, 0x0 }, 'F', new uint[] { 0xC0400000, 0x0 }, "S")]
        [TestCase("W FCONR", "FE 83 D1 D0", new uint[] { 0x11223344, 0x0, 0x0, 0x0 }, 'F', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("D FCONR", "FE 84 D1 D0", new uint[] { 0x11223344, 0x0, 0x40400000, 0xFFFFFFFF }, 'F', new uint[] { 0x40400001, 0x0 }, "")]
        [TestCase("D FCONR", "FE 84 D1 D0", new uint[] { 0x11223344, 0x0, 0x40400000, 0x80000000 }, 'F', new uint[] { 0x40400000, 0x0 }, "")]
        [TestCase("D FCONR", "FE 84 D1 D0", new uint[] { 0x11223344, 0x0, 0x40400001, 0x80000000 }, 'F', new uint[] { 0x40400002, 0x0 }, "")]
        [TestCase("D FCONR", "FE 84 D1 D0", new uint[] { 0x11223344, 0x0, 0xC0400000, 0x0 }, 'F', new uint[] { 0xC0400000, 0x0 }, "S")]
        [TestCase("W MULAD", "A8 D1 05", new uint[] { 0x3, 0x0, 0x4, 0x0 }, 'I', new uint[] { 0x11, 0x0 }, "")]
        [TestCase("W MULAD", "A8 D1 01", new uint[] { 0xFFFFFFFF, 0x0, 0x1, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "ZC")]
        [TestCase("W MULAD", "A8 D1 01", new uint[] { 0x7FFFFFFF, 0x0, 0x1, 0x0 }, 'I', new uint[] { 0x80000000, 0x0 }, "SO")]
        [TestCase("W MULAD", "A8 D1 01", new uint[] { 0xFFFFFFFF, 0x0, 0x5, 0x0 }, 'I', new uint[] { 0xFFFFFFFC, 0x0 }, "S")]
        [TestCase("H MULAD", "FC EC D1 05", new uint[] { 0xAABB0003, 0x0, 0xAABB0004, 0x0 }, 'I', new uint[] { 0x11, 0x0 }, "")]
        [TestCase("H MULAD", "FC EC D1 01", new uint[] { 0xAABBFFFF, 0x0, 0xAABB0001, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "ZC")]
        [TestCase("H MULAD", "FC EC D1 01", new uint[] { 0xAABB7FFF, 0x0, 0xAABB0001, 0x0 }, 'I', new uint[] { 0x8000, 0x0 }, "SO")]
        [TestCase("H MULAD", "FC EC D1 01", new uint[] { 0xAABBFFFF, 0x0, 0xAABB0005, 0x0 }, 'I', new uint[] { 0xFFFC, 0x0 }, "S")]
        [TestCase("BY MULAD", "FC E8 D1 05", new uint[] { 0xAABBCC03, 0x0, 0xAABBCC04, 0x0 }, 'I', new uint[] { 0x11, 0x0 }, "")]
        [TestCase("BY MULAD", "FC E8 D1 01", new uint[] { 0xAABBCCFF, 0x0, 0xAABBCC01, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "ZC")]
        [TestCase("BY MULAD", "FC E8 D1 01", new uint[] { 0xAABBCC7F, 0x0, 0xAABBCC01, 0x0 }, 'I', new uint[] { 0x80, 0x0 }, "SO")]
        [TestCase("BY MULAD", "FC E8 D1 01", new uint[] { 0xAABBCCFF, 0x0, 0xAABBCC05, 0x0 }, 'I', new uint[] { 0xFC, 0x0 }, "S")]
        [TestCase("W PSUM", "FD 00 D1 04", new uint[] { 0x5, 0x0, 0x3, 0x0 }, 'I', new uint[] { 0x11, 0x0 }, "")]
        [TestCase("W PSUM", "FD 00 D1 01", new uint[] { 0xFFFFFFFF, 0x0, 0x1, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "ZC")]
        [TestCase("W PSUM", "FD 00 D1 01", new uint[] { 0x7FFFFFFF, 0x0, 0x1, 0x0 }, 'I', new uint[] { 0x80000000, 0x0 }, "SO")]
        [TestCase("W PSUM", "FD 00 D1 05", new uint[] { 0x1, 0x0, 0xFFFFFFFF, 0x0 }, 'I', new uint[] { 0xFFFFFFFC, 0x0 }, "S")]
        [TestCase("H PSUM", "FC FC D1 04", new uint[] { 0xAABB0005, 0x0, 0xAABB0003, 0x0 }, 'I', new uint[] { 0x11, 0x0 }, "")]
        [TestCase("H PSUM", "FC FC D1 01", new uint[] { 0xAABBFFFF, 0x0, 0xAABB0001, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "ZC")]
        [TestCase("H PSUM", "FC FC D1 01", new uint[] { 0xAABB7FFF, 0x0, 0xAABB0001, 0x0 }, 'I', new uint[] { 0x8000, 0x0 }, "SO")]
        [TestCase("H PSUM", "FC FC D1 05", new uint[] { 0xAABB0001, 0x0, 0xAABBFFFF, 0x0 }, 'I', new uint[] { 0xFFFC, 0x0 }, "S")]
        [TestCase("BY PSUM", "FC F8 D1 04", new uint[] { 0xAABBCC05, 0x0, 0xAABBCC03, 0x0 }, 'I', new uint[] { 0x11, 0x0 }, "")]
        [TestCase("BY PSUM", "FC F8 D1 01", new uint[] { 0xAABBCCFF, 0x0, 0xAABBCC01, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "ZC")]
        [TestCase("BY PSUM", "FC F8 D1 01", new uint[] { 0xAABBCC7F, 0x0, 0xAABBCC01, 0x0 }, 'I', new uint[] { 0x80, 0x0 }, "SO")]
        [TestCase("BY PSUM", "FC F8 D1 05", new uint[] { 0xAABBCC01, 0x0, 0xAABBCCFF, 0x0 }, 'I', new uint[] { 0xFC, 0x0 }, "S")]
        [TestCase("F MULAD", "FC F0 D1 02", new uint[] { 0x40800000, 0x0, 0x40A00000, 0x0 }, 'F', new uint[] { 0x41000000, 0x0 }, "")]
        [TestCase("F MULAD", "FC F0 D1 01", new uint[] { 0xC0400000, 0x0, 0x40400000, 0x0 }, 'F', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("F MULAD", "FC F0 D1 01", new uint[] { 0xC0800000, 0x0, 0x40400000, 0x0 }, 'F', new uint[] { 0xC0400000, 0x0 }, "S")]
        [TestCase("F PSUM", "FD 04 D1 02", new uint[] { 0x40800000, 0x0, 0x40A00000, 0x0 }, 'F', new uint[] { 0x41000000, 0x0 }, "")]
        [TestCase("F PSUM", "FD 04 D1 01", new uint[] { 0xC0400000, 0x0, 0x40400000, 0x0 }, 'F', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("F PSUM", "FD 04 D1 01", new uint[] { 0xC0800000, 0x0, 0x40400000, 0x0 }, 'F', new uint[] { 0xC0400000, 0x0 }, "S")]
        [TestCase("D MULAD", "FC F4 D1 02", new uint[] { 0x40800000, 0x0, 0x40A00000, 0x0 }, 'D', new uint[] { 0x41000000, 0x0 }, "")]
        [TestCase("D MULAD", "FC F4 D1 01", new uint[] { 0xC0400000, 0x0, 0x40400000, 0x0 }, 'D', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("D MULAD", "FC F4 D1 01", new uint[] { 0xC0800000, 0x0, 0x40400000, 0x0 }, 'D', new uint[] { 0xC0400000, 0x0 }, "S")]
        [TestCase("D PSUM", "FD 08 D1 02", new uint[] { 0x40800000, 0x0, 0x40A00000, 0x0 }, 'D', new uint[] { 0x41000000, 0x0 }, "")]
        [TestCase("D PSUM", "FD 08 D1 01", new uint[] { 0xC0400000, 0x0, 0x40400000, 0x0 }, 'D', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("D PSUM", "FD 08 D1 01", new uint[] { 0xC0800000, 0x0, 0x40400000, 0x0 }, 'D', new uint[] { 0xC0400000, 0x0 }, "S")]
        [TestCase("D MULAD", "FC F4 D1 01", new uint[] { 0x40400000, 0x2, 0x40400000, 0x0 }, 'D', new uint[] { 0x40800000, 0x1 }, "")]
        [TestCase("D PSUM", "FD 08 D0 D1", new uint[] { 0x3FF00000, 0x89ABCDEF, 0x40D22345, 0x89ACCDEF }, 'D', new uint[] { 0x4095DEDD, 0x4204ADA1 }, "")]
        [TestCase("F AXI", "FC C0 D1 03", new uint[] { 0x11223344, 0x0, 0x40800000, 0x0 }, 'F', new uint[] { 0x41000000, 0x0 }, "")]
        [TestCase("F AXI", "FC C0 D1 00", new uint[] { 0x11223344, 0x0, 0x40800000, 0x0 }, 'F', new uint[] { 0x40400000, 0x0 }, "")]
        [TestCase("F AXI", "FC C0 D1 3F", new uint[] { 0x11223344, 0x0, 0x40800000, 0x0 }, 'F', new uint[] { 0x40000000, 0x0 }, "")]
        [TestCase("F AXI", "FC C0 D1 03", new uint[] { 0x11223344, 0x0, 0xC0800000, 0x0 }, 'F', new uint[] { 0xC1000000, 0x0 }, "S")]
        [TestCase("F AXI", "FC C0 D1 03", new uint[] { 0x11223344, 0x0, 0x0, 0x0 }, 'F', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("D AXI", "FC C4 D1 03", new uint[] { 0x11223344, 0x0, 0x40800000, 0x0 }, 'D', new uint[] { 0x41000000, 0x0 }, "")]
        [TestCase("D AXI", "FC C4 D1 00", new uint[] { 0x11223344, 0x0, 0x40800000, 0x0 }, 'D', new uint[] { 0x40400000, 0x0 }, "")]
        [TestCase("D AXI", "FC C4 D1 3F", new uint[] { 0x11223344, 0x0, 0x40800000, 0x0 }, 'D', new uint[] { 0x40000000, 0x0 }, "")]
        [TestCase("D AXI", "FC C4 D1 03", new uint[] { 0x11223344, 0x0, 0xC0800000, 0x0 }, 'D', new uint[] { 0xC1000000, 0x0 }, "S")]
        [TestCase("D AXI", "FC C4 D1 03", new uint[] { 0x11223344, 0x0, 0x0, 0x0 }, 'D', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("BY IXI", "FC C8 D1 03", new uint[] { 0x11223344, 0x0, 0xAABBCC03, 0x0 }, 'I', new uint[] { 0x1B, 0x0 }, "")]
        [TestCase("BY IXI", "FC C8 D1 03", new uint[] { 0x11223344, 0x0, 0xAABBCCFE, 0x0 }, 'I', new uint[] { 0xF8, 0x0 }, "S")]
        [TestCase("BY IXI", "FC C8 D1 3F", new uint[] { 0x11223344, 0x0, 0xAABBCC05, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("BY IXI", "FC C8 D1 3F", new uint[] { 0x11223344, 0x0, 0xAABBCCFF, 0x0 }, 'I', new uint[] { 0xFF, 0x0 }, "S")]
        [TestCase("BY IXI", "FC C8 D1 00", new uint[] { 0x11223344, 0x0, 0xAABBCC05, 0x0 }, 'I', new uint[] { 0x1, 0x0 }, "")]
        [TestCase("BY IXI", "FC C8 D1 03", new uint[] { 0x11223344, 0x0, 0xAABBCC00, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("H IXI", "FC CC D1 03", new uint[] { 0x11223344, 0x0, 0xAABB0003, 0x0 }, 'I', new uint[] { 0x1B, 0x0 }, "")]
        [TestCase("H IXI", "FC CC D1 03", new uint[] { 0x11223344, 0x0, 0xAABBFFFE, 0x0 }, 'I', new uint[] { 0xFFF8, 0x0 }, "S")]
        [TestCase("H IXI", "FC CC D1 3F", new uint[] { 0x11223344, 0x0, 0xAABB0005, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("H IXI", "FC CC D1 3F", new uint[] { 0x11223344, 0x0, 0xAABBFFFF, 0x0 }, 'I', new uint[] { 0xFFFF, 0x0 }, "S")]
        [TestCase("H IXI", "FC CC D1 00", new uint[] { 0x11223344, 0x0, 0xAABB0005, 0x0 }, 'I', new uint[] { 0x1, 0x0 }, "")]
        [TestCase("H IXI", "FC CC D1 03", new uint[] { 0x11223344, 0x0, 0xAABB0000, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("W IXI", "FC D0 D1 03", new uint[] { 0x11223344, 0x0, 0x3, 0x0 }, 'I', new uint[] { 0x1B, 0x0 }, "")]
        [TestCase("W IXI", "FC D0 D1 03", new uint[] { 0x11223344, 0x0, 0xFFFFFFFE, 0x0 }, 'I', new uint[] { 0xFFFFFFF8, 0x0 }, "S")]
        [TestCase("W IXI", "FC D0 D1 3F", new uint[] { 0x11223344, 0x0, 0x5, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("W IXI", "FC D0 D1 3F", new uint[] { 0x11223344, 0x0, 0xFFFFFFFF, 0x0 }, 'I', new uint[] { 0xFFFFFFFF, 0x0 }, "S")]
        [TestCase("W IXI", "FC D0 D1 00", new uint[] { 0x11223344, 0x0, 0x5, 0x0 }, 'I', new uint[] { 0x1, 0x0 }, "")]
        [TestCase("W IXI", "FC D0 D1 03", new uint[] { 0x11223344, 0x0, 0x0, 0x0 }, 'I', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("F SQRT", "FC D4 D1", new uint[] { 0x11223344, 0x0, 0x40C00000, 0x0 }, 'F', new uint[] { 0x40800000, 0x0 }, "")]
        [TestCase("D SQRT", "FC D8 D1", new uint[] { 0x11223344, 0x0, 0x40C00000, 0x0 }, 'D', new uint[] { 0x40800000, 0x0 }, "")]
        [TestCase("F SQRT", "FC D4 D1", new uint[] { 0x11223344, 0x0, 0x40880000, 0x0 }, 'F', new uint[] { 0x40600000, 0x0 }, "")]
        [TestCase("D SQRT", "FC D8 D1", new uint[] { 0x11223344, 0x0, 0x40880000, 0x0 }, 'D', new uint[] { 0x40600000, 0x0 }, "")]
        [TestCase("F SQRT", "FC D4 D1", new uint[] { 0x11223344, 0x0, 0x0, 0x0 }, 'F', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("D SQRT", "FC D8 D1", new uint[] { 0x11223344, 0x0, 0x0, 0x0 }, 'D', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("F SIN", "FF 58 D1", new uint[] { 0x11223344, 0x0, 0x0, 0x0 }, 'F', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("D SIN", "FF 84 D1", new uint[] { 0x11223344, 0x0, 0x0, 0x0 }, 'D', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("F ASIN", "FF 5C D1", new uint[] { 0x11223344, 0x0, 0x0, 0x0 }, 'F', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("F COS", "FF 60 D1", new uint[] { 0x11223344, 0x0, 0x0, 0x0 }, 'F', new uint[] { 0x40400000, 0x0 }, "")]
        [TestCase("D COS", "FF 8C D1", new uint[] { 0x11223344, 0x0, 0x0, 0x0 }, 'D', new uint[] { 0x40400000, 0x0 }, "")]
        [TestCase("F ACOS", "FF 64 D1", new uint[] { 0x11223344, 0x0, 0x40400000, 0x0 }, 'F', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("F TAN", "FF 68 D1", new uint[] { 0x11223344, 0x0, 0x0, 0x0 }, 'F', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("D TAN", "FF 94 D1", new uint[] { 0x11223344, 0x0, 0x0, 0x0 }, 'D', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("F ATAN", "FF 6C D1", new uint[] { 0x11223344, 0x0, 0x0, 0x0 }, 'F', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("F EXP", "FF 74 D1", new uint[] { 0x11223344, 0x0, 0x0, 0x0 }, 'F', new uint[] { 0x40400000, 0x0 }, "")]
        [TestCase("D EXP", "FF A0 D1", new uint[] { 0x11223344, 0x0, 0x0, 0x0 }, 'D', new uint[] { 0x40400000, 0x0 }, "")]
        [TestCase("F ALOG", "FF 78 D1", new uint[] { 0x11223344, 0x0, 0x40400000, 0x0 }, 'F', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("D ALOG", "FF A4 D1", new uint[] { 0x11223344, 0x0, 0x40400000, 0x0 }, 'D', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("F ALOG2", "FF 7C D1", new uint[] { 0x11223344, 0x0, 0x41000000, 0x0 }, 'F', new uint[] { 0x40A00000, 0x0 }, "")]
        [TestCase("D ALOG2", "FF A8 D1", new uint[] { 0x11223344, 0x0, 0x41000000, 0x0 }, 'D', new uint[] { 0x40A00000, 0x0 }, "")]
        [TestCase("F ALOG2", "FF 7C D1", new uint[] { 0x11223344, 0x0, 0x40000000, 0x0 }, 'F', new uint[] { 0xC0400000, 0x0 }, "S")]
        [TestCase("D ALOG2", "FF A8 D1", new uint[] { 0x11223344, 0x0, 0x40000000, 0x0 }, 'D', new uint[] { 0xC0400000, 0x0 }, "S")]
        [TestCase("F ALOG10", "FF 80 D1", new uint[] { 0x11223344, 0x0, 0x40400000, 0x0 }, 'F', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("D ALOG10", "FF AC D1", new uint[] { 0x11223344, 0x0, 0x40400000, 0x0 }, 'D', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("F POLY", "FC E0 D1 02 01 01 01", new uint[] { 0x11223344, 0x0, 0x40800000, 0x0 }, 'F', new uint[] { 0x40F00000, 0x0 }, "")]
        [TestCase("D POLY", "FC E4 D1 02 01 01 01", new uint[] { 0x11223344, 0x0, 0x40800000, 0x0 }, 'D', new uint[] { 0x40F00000, 0x0 }, "")]
        [TestCase("F POLY", "FC E0 D1 01 01 3E", new uint[] { 0x11223344, 0x0, 0x40800000, 0x0 }, 'F', new uint[] { 0x0, 0x0 }, "Z")]
        [TestCase("F POLY", "FC E0 D1 01 01 3D", new uint[] { 0x11223344, 0x0, 0x40800000, 0x0 }, 'F', new uint[] { 0xC0400000, 0x0 }, "S")]
        public void ResultAndStatus(string name, string code, uint[] before, char kind, uint[] result, string flags)
        {
            byte[] bytes = Convert.FromHexString(code.Replace(" ", ""));
            string expected = (kind == 'D' ? $"{result[0]:X8} {result[1]:X8} " : $"{result[0]:X8} ") + flags;
            for (int status = 0; status < 2; status++)
            {
                OracleState seed = new OracleState();
                for (int i = 0; i < 2; i++)
                {
                    seed.X[i] = before[2 * i];
                    seed.A[i] = before[2 * i];
                    seed.E[i] = before[2 * i + 1];
                }

                seed.Zro = status;
                seed.Cry = status;
                seed.Sgn = status;
                seed.Ovfl = status;
                OracleState micro = OracleRunner.RunMicroOnly(bytes, seed, null, null, out _, budgetOverride: 5000);
                OracleState ordinary = OracleRunner.RunFunctionalOnly(bytes, seed, null, null, out _);
                Assert.Multiple(() =>
                {
                    Assert.That(Text(micro, kind), Is.EqualTo(expected), $"{name} on the microcode, status {status}");
                    Assert.That(Text(ordinary, kind), Is.EqualTo(expected), $"{name} on the ordinary processor, status {status}");
                });
            }
        }

        /// <summary>
        /// The status bits after ASIN, ACOS and ATAN in 64 bits with the result 0. The manual (12.6, 12.8, 12.10) sets Z for such a result, and the ordinary processor does so. On the ND-500 all
        /// three end in 007004B, which saves the status with <c>ST,SAVF</c> but without <c>TYP,F</c>.
        /// </summary>
        /// <remarks>
        /// Without <c>TYP,F</c> the trap board takes zero and sign from the ALU (5109 sheet 3, 21G, 22E, 24B, 23B). On the slice (5108) zero is the A=B output of the ALU chips (sheet 2, 17E
        /// and 15E) and sign is their top bit (sheet 5, 16F), both ahead of the gate where the arithmetic unit's result comes in (sheet 1, 10A and 7A). The ALU works out the upper half of
        /// the first floating register less 1, with what the register held before the result is written.
        /// </remarks>
        /// <param name="code">
        /// The first two bytes of the instruction.
        /// </param>
        /// <param name="argument">
        /// The upper half of the argument.
        /// </param>
        /// <param name="old">
        /// The upper half of the first floating register before the instruction.
        /// </param>
        /// <param name="flags">
        /// The status bits that the microprogram leaves, of Z, C, S and O.
        /// </param>
        [TestCase("FF 88", 0x0u, 0x1u, "Z")]
        [TestCase("FF 88", 0x0u, 0x2u, "")]
        [TestCase("FF 88", 0x0u, 0x0u, "S")]
        [TestCase("FF 88", 0x0u, 0x80000001u, "S")]
        [TestCase("FF 90", 0x40400000u, 0x1u, "Z")]
        [TestCase("FF 90", 0x40400000u, 0x2u, "")]
        [TestCase("FF 90", 0x40400000u, 0x0u, "S")]
        [TestCase("FF 90", 0x40400000u, 0x80000001u, "S")]
        [TestCase("FF 98", 0x0u, 0x1u, "Z")]
        [TestCase("FF 98", 0x0u, 0x2u, "")]
        [TestCase("FF 98", 0x0u, 0x0u, "S")]
        [TestCase("FF 98", 0x0u, 0x80000001u, "S")]
        public void ArcFunctionsIn64Bits_StatusOfAZeroResult(string code, uint argument, uint old, string flags)
        {
            byte[] bytes = Convert.FromHexString(code.Replace(" ", "") + "D1");
            OracleState seed = new OracleState();
            seed.X[0] = 0x11223344;
            seed.A[0] = old;
            seed.A[1] = argument;
            OracleState micro = OracleRunner.RunMicroOnly(bytes, seed, null, null, out _, budgetOverride: 5000);
            OracleState ordinary = OracleRunner.RunFunctionalOnly(bytes, seed, null, null, out _);
            Assert.Multiple(() =>
            {
                Assert.That(Text(micro, 'D'), Is.EqualTo("00000000 00000000 " + flags), "on the microcode");
                Assert.That(Text(ordinary, 'D'), Is.EqualTo("00000000 00000000 Z"), "on the ordinary processor");
            });
        }

        private static string Text(OracleState end, char kind)
        {
            string number = kind == 'I' ? $"{end.X[0]:X8} " : kind == 'F' ? $"{end.A[0]:X8} " : $"{end.A[0]:X8} {end.E[0]:X8} ";
            return number + (end.Zro != 0 ? "Z" : "") + (end.Cry != 0 ? "C" : "") + (end.Sgn != 0 ? "S" : "") + (end.Ovfl != 0 ? "O" : "");
        }
    }
}
