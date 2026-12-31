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
    /// Loads, stores, moves, swaps, bits and bit fields against ND-05.009.4, chapter 10. The answers are worked out by hand and not taken from either processor.
    /// </summary>
    /// <remarks>
    /// The memory operand is a word, so that a byte or halfword that writes too much shows. The registers hold something above the data type for the same reason.
    /// </remarks>
    [TestFixture]
    public class MoveAndBitManualTests
    {
        private const uint LocalBase = 0x2000;
        private const uint Cell = LocalBase + 8;

        /// <summary>
        /// One instruction, with the status bits all 0 and all 1 before it. The operand C1 08 is the word at B.8.
        /// </summary>
        /// <param name="name">
        /// The name of the instruction, for the report.
        /// </param>
        /// <param name="code">
        /// The bytes of the instruction.
        /// </param>
        /// <param name="before">
        /// R1, R2 and the word in memory before the instruction.
        /// </param>
        /// <param name="after">
        /// The same three afterwards.
        /// </param>
        /// <param name="flags">
        /// The status bits that are set afterwards, of Z, C, S and O.
        /// </param>
        [TestCase("W := mem", "0C C1 08", new uint[] { 0x5, 0x5, 0x0 }, new uint[] { 0x0, 0x5, 0x0 }, "Z")]
        [TestCase("W := mem", "0C C1 08", new uint[] { 0x5, 0x5, 0x80000001 }, new uint[] { 0x80000001, 0x5, 0x80000001 }, "S")]
        [TestCase("W := mem", "0C C1 08", new uint[] { 0x5, 0x5, 0x1 }, new uint[] { 0x1, 0x5, 0x1 }, "")]
        [TestCase("H := mem", "08 C1 08", new uint[] { 0xFFFFFFFF, 0x5, 0x80007FFF }, new uint[] { 0x8000, 0x5, 0x80007FFF }, "S")]
        [TestCase("H := mem", "08 C1 08", new uint[] { 0xFFFFFFFF, 0x5, 0xFFFF }, new uint[] { 0x0, 0x5, 0xFFFF }, "Z")]
        [TestCase("H := mem", "08 C1 08", new uint[] { 0xFFFFFFFF, 0x5, 0x7FFF8000 }, new uint[] { 0x7FFF, 0x5, 0x7FFF8000 }, "")]
        [TestCase("BY := mem", "04 C1 08", new uint[] { 0xFFFFFFFF, 0x5, 0x80FFFFFF }, new uint[] { 0x80, 0x5, 0x80FFFFFF }, "S")]
        [TestCase("BY := mem", "04 C1 08", new uint[] { 0xFFFFFFFF, 0x5, 0xFFFFFF }, new uint[] { 0x0, 0x5, 0xFFFFFF }, "Z")]
        [TestCase("BY := mem", "04 C1 08", new uint[] { 0xFFFFFFFF, 0x5, 0x7FFFFFFF }, new uint[] { 0x7F, 0x5, 0x7FFFFFFF }, "")]
        [TestCase("BI := mem", "FC 04 C1 08", new uint[] { 0xFFFFFFFF, 0x5, 0x1000000 }, new uint[] { 0x1, 0x5, 0x1000000 }, "")]
        [TestCase("BI := mem", "FC 04 C1 08", new uint[] { 0xFFFFFFFF, 0x5, 0xFEFFFFFF }, new uint[] { 0x0, 0x5, 0xFEFFFFFF }, "Z")]
        [TestCase("BY := R2", "04 D1", new uint[] { 0x7, 0xAABBCC80, 0xA1B2C3D4 }, new uint[] { 0x80, 0xAABBCC80, 0xA1B2C3D4 }, "S")]
        [TestCase("BY := R2", "04 D1", new uint[] { 0x7, 0xAABBCC00, 0xA1B2C3D4 }, new uint[] { 0x0, 0xAABBCC00, 0xA1B2C3D4 }, "Z")]
        [TestCase("H := R2", "08 D1", new uint[] { 0x7, 0xAABB8000, 0xA1B2C3D4 }, new uint[] { 0x8000, 0xAABB8000, 0xA1B2C3D4 }, "S")]
        [TestCase("H := R2", "08 D1", new uint[] { 0x7, 0xAABB0000, 0xA1B2C3D4 }, new uint[] { 0x0, 0xAABB0000, 0xA1B2C3D4 }, "Z")]
        [TestCase("BI := R2", "FC 04 D1", new uint[] { 0x7, 0xAABBCCFE, 0xA1B2C3D4 }, new uint[] { 0x0, 0xAABBCCFE, 0xA1B2C3D4 }, "Z")]
        [TestCase("BI := R2", "FC 04 D1", new uint[] { 0x7, 0xAABBCC03, 0xA1B2C3D4 }, new uint[] { 0x1, 0xAABBCC03, 0xA1B2C3D4 }, "")]
        [TestCase("W := FF:B", "0C CD FF", new uint[] { 0x7, 0x7, 0xA1B2C3D4 }, new uint[] { 0xFFFFFFFF, 0x7, 0xA1B2C3D4 }, "S")]
        [TestCase("H := 80:B", "08 CD 80", new uint[] { 0x7, 0x7, 0xA1B2C3D4 }, new uint[] { 0xFF80, 0x7, 0xA1B2C3D4 }, "S")]
        [TestCase("W := 8000:H", "0C CE 80 00", new uint[] { 0x7, 0x7, 0xA1B2C3D4 }, new uint[] { 0xFFFF8000, 0x7, 0xA1B2C3D4 }, "S")]
        [TestCase("W := 0:S", "0C 00", new uint[] { 0x7, 0x7, 0xA1B2C3D4 }, new uint[] { 0x0, 0x7, 0xA1B2C3D4 }, "Z")]
        [TestCase("W := 5:S", "0C 05", new uint[] { 0x7, 0x7, 0xA1B2C3D4 }, new uint[] { 0x5, 0x7, 0xA1B2C3D4 }, "")]
        [TestCase("W =: mem", "20 C1 08", new uint[] { 0x80000000, 0x5, 0xA1B2C3D4 }, new uint[] { 0x80000000, 0x5, 0x80000000 }, "S")]
        [TestCase("W =: mem", "20 C1 08", new uint[] { 0x0, 0x5, 0xA1B2C3D4 }, new uint[] { 0x0, 0x5, 0x0 }, "Z")]
        [TestCase("H =: mem", "FC 10 C1 08", new uint[] { 0xAABB8000, 0x5, 0xA1B2C3D4 }, new uint[] { 0xAABB8000, 0x5, 0x8000C3D4 }, "S")]
        [TestCase("H =: mem", "FC 10 C1 08", new uint[] { 0xAABB0000, 0x5, 0xA1B2C3D4 }, new uint[] { 0xAABB0000, 0x5, 0xC3D4 }, "Z")]
        [TestCase("BY =: mem", "1C C1 08", new uint[] { 0xAABBCC80, 0x5, 0xA1B2C3D4 }, new uint[] { 0xAABBCC80, 0x5, 0x80B2C3D4 }, "S")]
        [TestCase("BY =: mem", "1C C1 08", new uint[] { 0xAABBCC00, 0x5, 0xA1B2C3D4 }, new uint[] { 0xAABBCC00, 0x5, 0xB2C3D4 }, "Z")]
        [TestCase("BI =: mem", "FC 0C C1 08", new uint[] { 0xAABBCCFE, 0x5, 0xA1B2C3D4 }, new uint[] { 0xAABBCCFE, 0x5, 0xA0B2C3D4 }, "Z")]
        [TestCase("BI =: mem", "FC 0C C1 08", new uint[] { 0x1, 0x5, 0xA0B2C3D4 }, new uint[] { 0x1, 0x5, 0xA1B2C3D4 }, "")]
        [TestCase("BY =: R2", "1C D1", new uint[] { 0xAABBCC80, 0xFFFFFFFF, 0xA1B2C3D4 }, new uint[] { 0xAABBCC80, 0x80, 0xA1B2C3D4 }, "S")]
        [TestCase("H =: R2", "FC 10 D1", new uint[] { 0xAABB8000, 0xFFFFFFFF, 0xA1B2C3D4 }, new uint[] { 0xAABB8000, 0x8000, 0xA1B2C3D4 }, "S")]
        [TestCase("BI =: R2", "FC 0C D1", new uint[] { 0x3, 0xFFFFFFFF, 0xA1B2C3D4 }, new uint[] { 0x3, 0x1, 0xA1B2C3D4 }, "")]
        [TestCase("W =: R2", "20 D1", new uint[] { 0x0, 0xFFFFFFFF, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xA1B2C3D4 }, "Z")]
        [TestCase("W MOVE mem,R2", "1A C1 08 D1", new uint[] { 0x5, 0x5, 0x80000000 }, new uint[] { 0x5, 0x80000000, 0x80000000 }, "S")]
        [TestCase("H MOVE mem,R2", "FC 14 C1 08 D1", new uint[] { 0x5, 0xFFFFFFFF, 0xA1B2C3D4 }, new uint[] { 0x5, 0xA1B2, 0xA1B2C3D4 }, "S")]
        [TestCase("BY MOVE mem,R2", "19 C1 08 D1", new uint[] { 0x5, 0xFFFFFFFF, 0xA1B2C3D4 }, new uint[] { 0x5, 0xA1, 0xA1B2C3D4 }, "S")]
        [TestCase("BI MOVE mem,R2", "FC 0B C1 08 D1", new uint[] { 0x5, 0xFFFFFFFF, 0xA1B2C3D4 }, new uint[] { 0x5, 0x1, 0xA1B2C3D4 }, "")]
        [TestCase("W MOVE R1,mem", "1A D0 C1 08", new uint[] { 0x0, 0x5, 0xA1B2C3D4 }, new uint[] { 0x0, 0x5, 0x0 }, "Z")]
        [TestCase("H MOVE R1,mem", "FC 14 D0 C1 08", new uint[] { 0xAABB0000, 0x5, 0xA1B2C3D4 }, new uint[] { 0xAABB0000, 0x5, 0xC3D4 }, "Z")]
        [TestCase("BY MOVE R1,mem", "19 D0 C1 08", new uint[] { 0xAABBCC00, 0x5, 0xA1B2C3D4 }, new uint[] { 0xAABBCC00, 0x5, 0xB2C3D4 }, "Z")]
        [TestCase("BI MOVE R1,mem", "FC 0B D0 C1 08", new uint[] { 0xAABBCCFE, 0x5, 0xA1B2C3D4 }, new uint[] { 0xAABBCCFE, 0x5, 0xA0B2C3D4 }, "Z")]
        [TestCase("W SWAP", "52 D0 D1", new uint[] { 0x0, 0x5, 0xA1B2C3D4 }, new uint[] { 0x5, 0x0, 0xA1B2C3D4 }, "Z")]
        [TestCase("W SWAP", "52 D0 D1", new uint[] { 0x80000000, 0x5, 0xA1B2C3D4 }, new uint[] { 0x5, 0x80000000, 0xA1B2C3D4 }, "S")]
        [TestCase("W SWAP mem", "52 C1 08 D0", new uint[] { 0x5, 0x5, 0xA1B2C3D4 }, new uint[] { 0xA1B2C3D4, 0x5, 0x5 }, "S")]
        [TestCase("H SWAP", "FC BF D0 D1", new uint[] { 0xAABB8000, 0xAABB0005, 0xA1B2C3D4 }, new uint[] { 0x5, 0x8000, 0xA1B2C3D4 }, "S")]
        [TestCase("H SWAP mem", "FC BF D0 C1 08", new uint[] { 0xAABB0000, 0x5, 0xA1B2C3D4 }, new uint[] { 0xA1B2, 0x5, 0xC3D4 }, "Z")]
        [TestCase("BY SWAP", "FC BE D0 D1", new uint[] { 0xAABBCC80, 0xAABBCC05, 0xA1B2C3D4 }, new uint[] { 0x5, 0x80, 0xA1B2C3D4 }, "S")]
        [TestCase("BY SWAP mem", "FC BE D0 C1 08", new uint[] { 0xAABBCC00, 0x5, 0xA1B2C3D4 }, new uint[] { 0xA1, 0x5, 0xB2C3D4 }, "Z")]
        [TestCase("BI SWAP", "FC BD D0 D1", new uint[] { 0x1, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x1, 0xA1B2C3D4 }, "")]
        [TestCase("BI SWAP mem", "FC BD D0 C1 08", new uint[] { 0x0, 0x5, 0xA1B2C3D4 }, new uint[] { 0x1, 0x5, 0xA0B2C3D4 }, "Z")]
        [TestCase("W GETBI", "FD D0 D1 1F", new uint[] { 0xFFFFFFFF, 0x80000000, 0xA1B2C3D4 }, new uint[] { 0x1, 0x80000000, 0xA1B2C3D4 }, "")]
        [TestCase("W GETBI", "FD D0 D1 1F", new uint[] { 0xFFFFFFFF, 0x7FFFFFFF, 0xA1B2C3D4 }, new uint[] { 0x0, 0x7FFFFFFF, 0xA1B2C3D4 }, "Z")]
        [TestCase("H GETBI", "FC B8 D1 0F", new uint[] { 0xFFFFFFFF, 0xAABB8000, 0xA1B2C3D4 }, new uint[] { 0x1, 0xAABB8000, 0xA1B2C3D4 }, "")]
        [TestCase("H GETBI", "FC B8 D1 0E", new uint[] { 0xFFFFFFFF, 0xAABB8000, 0xA1B2C3D4 }, new uint[] { 0x0, 0xAABB8000, 0xA1B2C3D4 }, "Z")]
        [TestCase("BY GETBI", "FC B4 D1 07", new uint[] { 0xFFFFFFFF, 0xAABBCC7F, 0xA1B2C3D4 }, new uint[] { 0x0, 0xAABBCC7F, 0xA1B2C3D4 }, "Z")]
        [TestCase("BY GETBI mem", "FC B4 C1 08 05", new uint[] { 0xFFFFFFFF, 0x5, 0xA1B2C3D4 }, new uint[] { 0x1, 0x5, 0xA1B2C3D4 }, "")]
        [TestCase("W PUTBI", "FD DC D1 1F", new uint[] { 0x1, 0x0, 0xA1B2C3D4 }, new uint[] { 0x1, 0x80000000, 0xA1B2C3D4 }, "")]
        [TestCase("W PUTBI", "FD DC D1 1F", new uint[] { 0x2, 0xFFFFFFFF, 0xA1B2C3D4 }, new uint[] { 0x2, 0x7FFFFFFF, 0xA1B2C3D4 }, "Z")]
        [TestCase("BY PUTBI mem", "FD D4 C1 08 04", new uint[] { 0x1, 0x5, 0xA1B2C3D4 }, new uint[] { 0x1, 0x5, 0xB1B2C3D4 }, "")]
        [TestCase("BY PUTBI mem", "FD D4 C1 08 00", new uint[] { 0x0, 0x5, 0xA1B2C3D4 }, new uint[] { 0x0, 0x5, 0xA0B2C3D4 }, "Z")]
        [TestCase("H PUTBI mem", "FD D8 C1 08 0F", new uint[] { 0x0, 0x5, 0xA1B2C3D4 }, new uint[] { 0x0, 0x5, 0x21B2C3D4 }, "Z")]
        [TestCase("W CLEBI", "FE 7F D1 1F", new uint[] { 0x5, 0xFFFFFFFF, 0xA1B2C3D4 }, new uint[] { 0x5, 0x7FFFFFFF, 0xA1B2C3D4 }, "Z")]
        [TestCase("BY CLEBI mem", "FE 7D C1 08 00", new uint[] { 0x5, 0x5, 0xA1B2C3D4 }, new uint[] { 0x5, 0x5, 0xA0B2C3D4 }, "Z")]
        [TestCase("H CLEBI mem", "FE 7E C1 08 01", new uint[] { 0x5, 0x5, 0xA1B2C3D4 }, new uint[] { 0x5, 0x5, 0xA1B0C3D4 }, "Z")]
        [TestCase("W SETBI", "FE 82 D1 1F", new uint[] { 0x5, 0x0, 0xA1B2C3D4 }, new uint[] { 0x5, 0x80000000, 0xA1B2C3D4 }, "")]
        [TestCase("BY SETBI mem", "FE 80 C1 08 01", new uint[] { 0x5, 0x5, 0xA1B2C3D4 }, new uint[] { 0x5, 0x5, 0xA3B2C3D4 }, "")]
        [TestCase("H SETBI mem", "FE 81 C1 08 00", new uint[] { 0x5, 0x5, 0xA1B2C3D4 }, new uint[] { 0x5, 0x5, 0xA1B3C3D4 }, "")]
        [TestCase("W GETBF", "FD E8 D1 0B 08", new uint[] { 0xFFFFFFFF, 0x7F800, 0xA1B2C3D4 }, new uint[] { 0xFF, 0x7F800, 0xA1B2C3D4 }, "S")]
        [TestCase("W GETBF", "FD E8 D1 0B 08", new uint[] { 0xFFFFFFFF, 0xFFF807FF, 0xA1B2C3D4 }, new uint[] { 0x0, 0xFFF807FF, 0xA1B2C3D4 }, "Z")]
        [TestCase("W GETBF", "FD E8 D1 0B 08", new uint[] { 0xFFFFFFFF, 0x800, 0xA1B2C3D4 }, new uint[] { 0x1, 0x800, 0xA1B2C3D4 }, "")]
        [TestCase("W GETBF", "FD E8 D1 00 CD 20", new uint[] { 0xFFFFFFFF, 0x80000001, 0xA1B2C3D4 }, new uint[] { 0x80000001, 0x80000001, 0xA1B2C3D4 }, "S")]
        [TestCase("W GETBF", "FD E8 D1 05 01", new uint[] { 0xFFFFFFFF, 0x20, 0xA1B2C3D4 }, new uint[] { 0x1, 0x20, 0xA1B2C3D4 }, "S")]
        [TestCase("H GETBF", "FD E4 D1 08 08", new uint[] { 0xFFFFFFFF, 0xAABB80FF, 0xA1B2C3D4 }, new uint[] { 0x80, 0xAABB80FF, 0xA1B2C3D4 }, "S")]
        [TestCase("BY GETBF", "FD E0 D1 04 04", new uint[] { 0xFFFFFFFF, 0xAABBCC70, 0xA1B2C3D4 }, new uint[] { 0x7, 0xAABBCC70, 0xA1B2C3D4 }, "")]
        [TestCase("BY GETBF mem", "FD E0 C1 08 04 04", new uint[] { 0xFFFFFFFF, 0x5, 0xA1B2C3D4 }, new uint[] { 0xA, 0x5, 0xA1B2C3D4 }, "S")]
        [TestCase("W PUTBF", "FD F4 D1 0B 08", new uint[] { 0xFFFFFF80, 0xFFFFFFFF, 0xA1B2C3D4 }, new uint[] { 0xFFFFFF80, 0xFFFC07FF, 0xA1B2C3D4 }, "S")]
        [TestCase("W PUTBF", "FD F4 D1 0B 08", new uint[] { 0xFFFFFF00, 0xFFFFFFFF, 0xA1B2C3D4 }, new uint[] { 0xFFFFFF00, 0xFFF807FF, 0xA1B2C3D4 }, "Z")]
        [TestCase("W PUTBF", "FD F4 D1 00 CD 20", new uint[] { 0x80000001, 0x5, 0xA1B2C3D4 }, new uint[] { 0x80000001, 0x80000001, 0xA1B2C3D4 }, "S")]
        [TestCase("BY PUTBF mem", "FD EC C1 08 04 04", new uint[] { 0x7, 0x5, 0xA1B2C3D4 }, new uint[] { 0x7, 0x5, 0x71B2C3D4 }, "")]
        [TestCase("H PUTBF mem", "FD F0 C1 08 08 08", new uint[] { 0xFF00, 0x5, 0xA1B2C3D4 }, new uint[] { 0xFF00, 0x5, 0xB2C3D4 }, "Z")]
        [TestCase("BI AND", "FD CC D1", new uint[] { 0xAABBCC03, 0xAABBCC01, 0xA1B2C3D4 }, new uint[] { 0x1, 0xAABBCC01, 0xA1B2C3D4 }, "")]
        [TestCase("BI AND", "FD CC D1", new uint[] { 0xAABBCC03, 0xAABBCC02, 0xA1B2C3D4 }, new uint[] { 0x0, 0xAABBCC02, 0xA1B2C3D4 }, "Z")]
        [TestCase("BI OR", "FD F8 D1", new uint[] { 0xAABBCC02, 0xAABBCC01, 0xA1B2C3D4 }, new uint[] { 0x1, 0xAABBCC01, 0xA1B2C3D4 }, "")]
        [TestCase("BI OR", "FD F8 D1", new uint[] { 0xAABBCC02, 0xAABBCC02, 0xA1B2C3D4 }, new uint[] { 0x0, 0xAABBCC02, 0xA1B2C3D4 }, "Z")]
        [TestCase("BI XOR", "FD FC D1", new uint[] { 0xAABBCC03, 0xAABBCC01, 0xA1B2C3D4 }, new uint[] { 0x0, 0xAABBCC01, 0xA1B2C3D4 }, "Z")]
        [TestCase("BI XOR", "FD FC D1", new uint[] { 0xAABBCC02, 0xAABBCC01, 0xA1B2C3D4 }, new uint[] { 0x1, 0xAABBCC01, 0xA1B2C3D4 }, "")]
        [TestCase("BI INV", "FE 10", new uint[] { 0xAABBCCFE, 0x5, 0xA1B2C3D4 }, new uint[] { 0x1, 0x5, 0xA1B2C3D4 }, "")]
        [TestCase("BI INV", "FE 10", new uint[] { 0xAABBCC01, 0x5, 0xA1B2C3D4 }, new uint[] { 0x0, 0x5, 0xA1B2C3D4 }, "Z")]
        [TestCase("BI COMP", "FC 18 D1", new uint[] { 0xAABBCC01, 0xAABBCC03, 0xA1B2C3D4 }, new uint[] { 0xAABBCC01, 0xAABBCC03, 0xA1B2C3D4 }, "ZC")]
        [TestCase("BI COMP", "FC 18 D1", new uint[] { 0x1, 0x0, 0xA1B2C3D4 }, new uint[] { 0x1, 0x0, 0xA1B2C3D4 }, "C")]
        [TestCase("BI TEST mem", "41 C1 08", new uint[] { 0x5, 0x5, 0xA1B2C3D4 }, new uint[] { 0x5, 0x5, 0xA1B2C3D4 }, "C")]
        [TestCase("BI TEST", "41 D1", new uint[] { 0x5, 0xAABBCCFE, 0xA1B2C3D4 }, new uint[] { 0x5, 0xAABBCCFE, 0xA1B2C3D4 }, "ZC")]
        [TestCase("BI STZ mem", "FC 85 C1 08", new uint[] { 0x5, 0x5, 0xA1B2C3D4 }, new uint[] { 0x5, 0x5, 0xA0B2C3D4 }, "Z")]
        [TestCase("BY STZ mem", "48 C1 08", new uint[] { 0x5, 0x5, 0xA1B2C3D4 }, new uint[] { 0x5, 0x5, 0xB2C3D4 }, "Z")]
        [TestCase("H STZ mem", "49 C1 08", new uint[] { 0x5, 0x5, 0xA1B2C3D4 }, new uint[] { 0x5, 0x5, 0xC3D4 }, "Z")]
        [TestCase("BI SET1 mem", "FC 86 C1 08", new uint[] { 0x5, 0x5, 0xA0B2C3D4 }, new uint[] { 0x5, 0x5, 0xA1B2C3D4 }, "")]
        [TestCase("BY SET1 mem", "FC 87 C1 08", new uint[] { 0x5, 0x5, 0xA1B2C3D4 }, new uint[] { 0x5, 0x5, 0x1B2C3D4 }, "")]
        [TestCase("H SET1 mem", "FC 88 C1 08", new uint[] { 0x5, 0x5, 0xA1B2C3D4 }, new uint[] { 0x5, 0x5, 0x1C3D4 }, "")]
        [TestCase("W SET1 mem", "4D C1 08", new uint[] { 0x5, 0x5, 0xA1B2C3D4 }, new uint[] { 0x5, 0x5, 0x1 }, "")]
        [TestCase("BY INCR mem", "FC 8A C1 08", new uint[] { 0x5, 0x5, 0xFFB2C3D4 }, new uint[] { 0x5, 0x5, 0xB2C3D4 }, "ZC")]
        [TestCase("H DECR mem", "FC 8D C1 08", new uint[] { 0x5, 0x5, 0xC3D4 }, new uint[] { 0x5, 0x5, 0xFFFFC3D4 }, "S")]
        public void RegistersMemoryAndStatus(string name, string code, uint[] before, uint[] after, string flags)
        {
            byte[] bytes = Convert.FromHexString(code.Replace(" ", ""));
            OracleRunner.MemCell[] memory = [new OracleRunner.MemCell(Cell, 4, before[2])];
            string expected = $"{after[0]:X8} {after[1]:X8} {after[2]:X8} {flags}";
            for (int status = 0; status < 2; status++)
            {
                OracleState seed = new OracleState();
                seed.B = LocalBase;
                seed.X[0] = before[0];
                seed.X[1] = before[1];
                seed.Zro = status;
                seed.Cry = status;
                seed.Sgn = status;
                seed.Ovfl = status;
                OracleState micro = OracleRunner.RunMicroOnly(bytes, seed, memory, memory, out uint[] microMemory);
                OracleState ordinary = OracleRunner.RunFunctionalOnly(bytes, seed, memory, memory, out uint[] ordinaryMemory);
                Assert.Multiple(() =>
                {
                    Assert.That(Text(micro, microMemory), Is.EqualTo(expected), $"{name} on the microcode, status {status}");
                    Assert.That(Text(ordinary, ordinaryMemory), Is.EqualTo(expected), $"{name} on the ordinary processor, status {status}");
                });
            }
        }

        private static string Text(OracleState end, uint[] memory)
        {
            string set = (end.Zro != 0 ? "Z" : "") + (end.Cry != 0 ? "C" : "") + (end.Sgn != 0 ? "S" : "") + (end.Ovfl != 0 ? "O" : "");
            return $"{end.X[0]:X8} {end.X[1]:X8} {memory[0]:X8} {set}";
        }
    }
}
