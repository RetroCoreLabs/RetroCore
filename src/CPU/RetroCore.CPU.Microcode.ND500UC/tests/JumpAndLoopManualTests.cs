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
    /// Jumps and loops against ND-05.009.4, sections 13.1 and 13.3 to 13.6. The answers are worked out by hand and not taken from either processor.
    /// </summary>
    [TestFixture]
    public class JumpAndLoopManualTests
    {
        private const uint Target = OracleRunner.Program + 0x10;

        /// <summary>
        /// A loop instruction with a displacement of 16. The step is taken with its sign, and the loop ends when the new index has passed the limit.
        /// </summary>
        /// <param name="name">
        /// The name of the instruction, for the report.
        /// </param>
        /// <param name="code">
        /// The bytes of the instruction.
        /// </param>
        /// <param name="registers">
        /// The first three registers: the index, then the limit, or the step and the limit.
        /// </param>
        /// <param name="kind">
        /// The registers: I integer and F floating.
        /// </param>
        /// <param name="index">
        /// The index afterwards.
        /// </param>
        /// <param name="jumps">
        /// True when the program goes to the start of the loop.
        /// </param>
        /// <param name="length">
        /// The length of the instruction.
        /// </param>
        /// <param name="flags">
        /// The status bits that are set afterwards, of Z, C, S and O.
        /// </param>
        [TestCase("W LOOPI", "BF D0 D1 10", new uint[] { 0x3, 0x5, 0x0 }, 'I', 0x4u, true, 4u, "")]
        [TestCase("W LOOPI", "BF D0 D1 10", new uint[] { 0x4, 0x5, 0x0 }, 'I', 0x5u, true, 4u, "")]
        [TestCase("W LOOPI", "BF D0 D1 10", new uint[] { 0x5, 0x5, 0x0 }, 'I', 0x6u, false, 4u, "")]
        [TestCase("W LOOPI", "BF D0 D1 10", new uint[] { 0xFFFFFFFF, 0x5, 0x0 }, 'I', 0x0u, true, 4u, "Z")]
        [TestCase("W LOOPI", "BF D0 D1 10", new uint[] { 0xFFFFFFFE, 0xFFFFFFFF, 0x0 }, 'I', 0xFFFFFFFFu, true, 4u, "S")]
        [TestCase("W LOOPI", "E1 D0 D1 00 10", new uint[] { 0x3, 0x5, 0x0 }, 'I', 0x4u, true, 5u, "")]
        [TestCase("W LOOPI", "E1 D0 D1 00 10", new uint[] { 0x4, 0x5, 0x0 }, 'I', 0x5u, true, 5u, "")]
        [TestCase("W LOOPI", "E1 D0 D1 00 10", new uint[] { 0x5, 0x5, 0x0 }, 'I', 0x6u, false, 5u, "")]
        [TestCase("W LOOPI", "E1 D0 D1 00 10", new uint[] { 0xFFFFFFFF, 0x5, 0x0 }, 'I', 0x0u, true, 5u, "Z")]
        [TestCase("W LOOPI", "E1 D0 D1 00 10", new uint[] { 0xFFFFFFFE, 0xFFFFFFFF, 0x0 }, 'I', 0xFFFFFFFFu, true, 5u, "S")]
        [TestCase("W LOOPD", "FD 25 D0 D1 10", new uint[] { 0x5, 0x3, 0x0 }, 'I', 0x4u, true, 5u, "")]
        [TestCase("W LOOPD", "FD 25 D0 D1 10", new uint[] { 0x4, 0x3, 0x0 }, 'I', 0x3u, true, 5u, "")]
        [TestCase("W LOOPD", "FD 25 D0 D1 10", new uint[] { 0x3, 0x3, 0x0 }, 'I', 0x2u, false, 5u, "")]
        [TestCase("W LOOPD", "FD 25 D0 D1 10", new uint[] { 0x1, 0x0, 0x0 }, 'I', 0x0u, true, 5u, "Z")]
        [TestCase("W LOOPD", "FD 25 D0 D1 10", new uint[] { 0x0, 0x0, 0x0 }, 'I', 0xFFFFFFFFu, false, 5u, "S")]
        [TestCase("W LOOPD", "FD 2A D0 D1 00 10", new uint[] { 0x5, 0x3, 0x0 }, 'I', 0x4u, true, 6u, "")]
        [TestCase("W LOOPD", "FD 2A D0 D1 00 10", new uint[] { 0x4, 0x3, 0x0 }, 'I', 0x3u, true, 6u, "")]
        [TestCase("W LOOPD", "FD 2A D0 D1 00 10", new uint[] { 0x3, 0x3, 0x0 }, 'I', 0x2u, false, 6u, "")]
        [TestCase("W LOOPD", "FD 2A D0 D1 00 10", new uint[] { 0x1, 0x0, 0x0 }, 'I', 0x0u, true, 6u, "Z")]
        [TestCase("W LOOPD", "FD 2A D0 D1 00 10", new uint[] { 0x0, 0x0, 0x0 }, 'I', 0xFFFFFFFFu, false, 6u, "S")]
        [TestCase("W LOOP", "FD 2F D0 D1 D2 10", new uint[] { 0x3, 0x2, 0x5 }, 'I', 0x5u, true, 6u, "")]
        [TestCase("W LOOP", "FD 2F D0 D1 D2 10", new uint[] { 0x4, 0x2, 0x5 }, 'I', 0x6u, false, 6u, "")]
        [TestCase("W LOOP", "FD 2F D0 D1 D2 10", new uint[] { 0x5, 0xFFFFFFFE, 0x3 }, 'I', 0x3u, true, 6u, "")]
        [TestCase("W LOOP", "FD 2F D0 D1 D2 10", new uint[] { 0x4, 0xFFFFFFFE, 0x3 }, 'I', 0x2u, false, 6u, "")]
        [TestCase("W LOOP", "FD 2F D0 D1 D2 10", new uint[] { 0x2, 0xFFFFFFFE, 0xFFFFFFFF }, 'I', 0x0u, true, 6u, "Z")]
        [TestCase("W LOOP", "FD 34 D0 D1 D2 00 10", new uint[] { 0x3, 0x2, 0x5 }, 'I', 0x5u, true, 7u, "")]
        [TestCase("W LOOP", "FD 34 D0 D1 D2 00 10", new uint[] { 0x4, 0x2, 0x5 }, 'I', 0x6u, false, 7u, "")]
        [TestCase("W LOOP", "FD 34 D0 D1 D2 00 10", new uint[] { 0x5, 0xFFFFFFFE, 0x3 }, 'I', 0x3u, true, 7u, "")]
        [TestCase("W LOOP", "FD 34 D0 D1 D2 00 10", new uint[] { 0x4, 0xFFFFFFFE, 0x3 }, 'I', 0x2u, false, 7u, "")]
        [TestCase("W LOOP", "FD 34 D0 D1 D2 00 10", new uint[] { 0x2, 0xFFFFFFFE, 0xFFFFFFFF }, 'I', 0x0u, true, 7u, "Z")]
        [TestCase("H LOOPI", "FC DF D0 D1 10", new uint[] { 0xAABB0003, 0xAABB0005, 0x0 }, 'I', 0x4u, true, 5u, "")]
        [TestCase("H LOOPI", "FC DF D0 D1 10", new uint[] { 0xAABB0004, 0xAABB0005, 0x0 }, 'I', 0x5u, true, 5u, "")]
        [TestCase("H LOOPI", "FC DF D0 D1 10", new uint[] { 0xAABB0005, 0xAABB0005, 0x0 }, 'I', 0x6u, false, 5u, "")]
        [TestCase("H LOOPI", "FC DF D0 D1 10", new uint[] { 0xAABBFFFF, 0xAABB0005, 0x0 }, 'I', 0x0u, true, 5u, "Z")]
        [TestCase("H LOOPI", "FC DF D0 D1 10", new uint[] { 0xAABBFFFE, 0xAABBFFFF, 0x0 }, 'I', 0xFFFFu, true, 5u, "S")]
        [TestCase("H LOOPI", "FD 1F D0 D1 00 10", new uint[] { 0xAABB0003, 0xAABB0005, 0x0 }, 'I', 0x4u, true, 6u, "")]
        [TestCase("H LOOPI", "FD 1F D0 D1 00 10", new uint[] { 0xAABB0004, 0xAABB0005, 0x0 }, 'I', 0x5u, true, 6u, "")]
        [TestCase("H LOOPI", "FD 1F D0 D1 00 10", new uint[] { 0xAABB0005, 0xAABB0005, 0x0 }, 'I', 0x6u, false, 6u, "")]
        [TestCase("H LOOPI", "FD 1F D0 D1 00 10", new uint[] { 0xAABBFFFF, 0xAABB0005, 0x0 }, 'I', 0x0u, true, 6u, "Z")]
        [TestCase("H LOOPI", "FD 1F D0 D1 00 10", new uint[] { 0xAABBFFFE, 0xAABBFFFF, 0x0 }, 'I', 0xFFFFu, true, 6u, "S")]
        [TestCase("H LOOPD", "FD 24 D0 D1 10", new uint[] { 0xAABB0005, 0xAABB0003, 0x0 }, 'I', 0x4u, true, 5u, "")]
        [TestCase("H LOOPD", "FD 24 D0 D1 10", new uint[] { 0xAABB0004, 0xAABB0003, 0x0 }, 'I', 0x3u, true, 5u, "")]
        [TestCase("H LOOPD", "FD 24 D0 D1 10", new uint[] { 0xAABB0003, 0xAABB0003, 0x0 }, 'I', 0x2u, false, 5u, "")]
        [TestCase("H LOOPD", "FD 24 D0 D1 10", new uint[] { 0xAABB0001, 0xAABB0000, 0x0 }, 'I', 0x0u, true, 5u, "Z")]
        [TestCase("H LOOPD", "FD 24 D0 D1 10", new uint[] { 0xAABB0000, 0xAABB0000, 0x0 }, 'I', 0xFFFFu, false, 5u, "S")]
        [TestCase("H LOOPD", "FD 29 D0 D1 00 10", new uint[] { 0xAABB0005, 0xAABB0003, 0x0 }, 'I', 0x4u, true, 6u, "")]
        [TestCase("H LOOPD", "FD 29 D0 D1 00 10", new uint[] { 0xAABB0004, 0xAABB0003, 0x0 }, 'I', 0x3u, true, 6u, "")]
        [TestCase("H LOOPD", "FD 29 D0 D1 00 10", new uint[] { 0xAABB0003, 0xAABB0003, 0x0 }, 'I', 0x2u, false, 6u, "")]
        [TestCase("H LOOPD", "FD 29 D0 D1 00 10", new uint[] { 0xAABB0001, 0xAABB0000, 0x0 }, 'I', 0x0u, true, 6u, "Z")]
        [TestCase("H LOOPD", "FD 29 D0 D1 00 10", new uint[] { 0xAABB0000, 0xAABB0000, 0x0 }, 'I', 0xFFFFu, false, 6u, "S")]
        [TestCase("H LOOP", "FD 2E D0 D1 D2 10", new uint[] { 0xAABB0003, 0xAABB0002, 0xAABB0005 }, 'I', 0x5u, true, 6u, "")]
        [TestCase("H LOOP", "FD 2E D0 D1 D2 10", new uint[] { 0xAABB0004, 0xAABB0002, 0xAABB0005 }, 'I', 0x6u, false, 6u, "")]
        [TestCase("H LOOP", "FD 2E D0 D1 D2 10", new uint[] { 0xAABB0005, 0xAABBFFFE, 0xAABB0003 }, 'I', 0x3u, true, 6u, "")]
        [TestCase("H LOOP", "FD 2E D0 D1 D2 10", new uint[] { 0xAABB0004, 0xAABBFFFE, 0xAABB0003 }, 'I', 0x2u, false, 6u, "")]
        [TestCase("H LOOP", "FD 2E D0 D1 D2 10", new uint[] { 0xAABB0002, 0xAABBFFFE, 0xAABBFFFF }, 'I', 0x0u, true, 6u, "Z")]
        [TestCase("H LOOP", "FD 33 D0 D1 D2 00 10", new uint[] { 0xAABB0003, 0xAABB0002, 0xAABB0005 }, 'I', 0x5u, true, 7u, "")]
        [TestCase("H LOOP", "FD 33 D0 D1 D2 00 10", new uint[] { 0xAABB0004, 0xAABB0002, 0xAABB0005 }, 'I', 0x6u, false, 7u, "")]
        [TestCase("H LOOP", "FD 33 D0 D1 D2 00 10", new uint[] { 0xAABB0005, 0xAABBFFFE, 0xAABB0003 }, 'I', 0x3u, true, 7u, "")]
        [TestCase("H LOOP", "FD 33 D0 D1 D2 00 10", new uint[] { 0xAABB0004, 0xAABBFFFE, 0xAABB0003 }, 'I', 0x2u, false, 7u, "")]
        [TestCase("H LOOP", "FD 33 D0 D1 D2 00 10", new uint[] { 0xAABB0002, 0xAABBFFFE, 0xAABBFFFF }, 'I', 0x0u, true, 7u, "Z")]
        [TestCase("BY LOOPI", "FC DE D0 D1 10", new uint[] { 0xAABBCC03, 0xAABBCC05, 0x0 }, 'I', 0x4u, true, 5u, "")]
        [TestCase("BY LOOPI", "FC DE D0 D1 10", new uint[] { 0xAABBCC04, 0xAABBCC05, 0x0 }, 'I', 0x5u, true, 5u, "")]
        [TestCase("BY LOOPI", "FC DE D0 D1 10", new uint[] { 0xAABBCC05, 0xAABBCC05, 0x0 }, 'I', 0x6u, false, 5u, "")]
        [TestCase("BY LOOPI", "FC DE D0 D1 10", new uint[] { 0xAABBCCFF, 0xAABBCC05, 0x0 }, 'I', 0x0u, true, 5u, "Z")]
        [TestCase("BY LOOPI", "FC DE D0 D1 10", new uint[] { 0xAABBCCFE, 0xAABBCCFF, 0x0 }, 'I', 0xFFu, true, 5u, "S")]
        [TestCase("BY LOOPI", "FD 1E D0 D1 00 10", new uint[] { 0xAABBCC03, 0xAABBCC05, 0x0 }, 'I', 0x4u, true, 6u, "")]
        [TestCase("BY LOOPI", "FD 1E D0 D1 00 10", new uint[] { 0xAABBCC04, 0xAABBCC05, 0x0 }, 'I', 0x5u, true, 6u, "")]
        [TestCase("BY LOOPI", "FD 1E D0 D1 00 10", new uint[] { 0xAABBCC05, 0xAABBCC05, 0x0 }, 'I', 0x6u, false, 6u, "")]
        [TestCase("BY LOOPI", "FD 1E D0 D1 00 10", new uint[] { 0xAABBCCFF, 0xAABBCC05, 0x0 }, 'I', 0x0u, true, 6u, "Z")]
        [TestCase("BY LOOPI", "FD 1E D0 D1 00 10", new uint[] { 0xAABBCCFE, 0xAABBCCFF, 0x0 }, 'I', 0xFFu, true, 6u, "S")]
        [TestCase("BY LOOPD", "FD 23 D0 D1 10", new uint[] { 0xAABBCC05, 0xAABBCC03, 0x0 }, 'I', 0x4u, true, 5u, "")]
        [TestCase("BY LOOPD", "FD 23 D0 D1 10", new uint[] { 0xAABBCC04, 0xAABBCC03, 0x0 }, 'I', 0x3u, true, 5u, "")]
        [TestCase("BY LOOPD", "FD 23 D0 D1 10", new uint[] { 0xAABBCC03, 0xAABBCC03, 0x0 }, 'I', 0x2u, false, 5u, "")]
        [TestCase("BY LOOPD", "FD 23 D0 D1 10", new uint[] { 0xAABBCC01, 0xAABBCC00, 0x0 }, 'I', 0x0u, true, 5u, "Z")]
        [TestCase("BY LOOPD", "FD 23 D0 D1 10", new uint[] { 0xAABBCC00, 0xAABBCC00, 0x0 }, 'I', 0xFFu, false, 5u, "S")]
        [TestCase("BY LOOPD", "FD 28 D0 D1 00 10", new uint[] { 0xAABBCC05, 0xAABBCC03, 0x0 }, 'I', 0x4u, true, 6u, "")]
        [TestCase("BY LOOPD", "FD 28 D0 D1 00 10", new uint[] { 0xAABBCC04, 0xAABBCC03, 0x0 }, 'I', 0x3u, true, 6u, "")]
        [TestCase("BY LOOPD", "FD 28 D0 D1 00 10", new uint[] { 0xAABBCC03, 0xAABBCC03, 0x0 }, 'I', 0x2u, false, 6u, "")]
        [TestCase("BY LOOPD", "FD 28 D0 D1 00 10", new uint[] { 0xAABBCC01, 0xAABBCC00, 0x0 }, 'I', 0x0u, true, 6u, "Z")]
        [TestCase("BY LOOPD", "FD 28 D0 D1 00 10", new uint[] { 0xAABBCC00, 0xAABBCC00, 0x0 }, 'I', 0xFFu, false, 6u, "S")]
        [TestCase("BY LOOP", "FD 2D D0 D1 D2 10", new uint[] { 0xAABBCC03, 0xAABBCC02, 0xAABBCC05 }, 'I', 0x5u, true, 6u, "")]
        [TestCase("BY LOOP", "FD 2D D0 D1 D2 10", new uint[] { 0xAABBCC04, 0xAABBCC02, 0xAABBCC05 }, 'I', 0x6u, false, 6u, "")]
        [TestCase("BY LOOP", "FD 2D D0 D1 D2 10", new uint[] { 0xAABBCC05, 0xAABBCCFE, 0xAABBCC03 }, 'I', 0x3u, true, 6u, "")]
        [TestCase("BY LOOP", "FD 2D D0 D1 D2 10", new uint[] { 0xAABBCC04, 0xAABBCCFE, 0xAABBCC03 }, 'I', 0x2u, false, 6u, "")]
        [TestCase("BY LOOP", "FD 2D D0 D1 D2 10", new uint[] { 0xAABBCC02, 0xAABBCCFE, 0xAABBCCFF }, 'I', 0x0u, true, 6u, "Z")]
        [TestCase("BY LOOP", "FD 32 D0 D1 D2 00 10", new uint[] { 0xAABBCC03, 0xAABBCC02, 0xAABBCC05 }, 'I', 0x5u, true, 7u, "")]
        [TestCase("BY LOOP", "FD 32 D0 D1 D2 00 10", new uint[] { 0xAABBCC04, 0xAABBCC02, 0xAABBCC05 }, 'I', 0x6u, false, 7u, "")]
        [TestCase("BY LOOP", "FD 32 D0 D1 D2 00 10", new uint[] { 0xAABBCC05, 0xAABBCCFE, 0xAABBCC03 }, 'I', 0x3u, true, 7u, "")]
        [TestCase("BY LOOP", "FD 32 D0 D1 D2 00 10", new uint[] { 0xAABBCC04, 0xAABBCCFE, 0xAABBCC03 }, 'I', 0x2u, false, 7u, "")]
        [TestCase("BY LOOP", "FD 32 D0 D1 D2 00 10", new uint[] { 0xAABBCC02, 0xAABBCCFE, 0xAABBCCFF }, 'I', 0x0u, true, 7u, "Z")]
        [TestCase("F LOOPI", "FD 1C D0 D1 10", new uint[] { 0x40A00000, 0x40D00000, 0x0 }, 'F', 0x40C00000u, true, 5u, "")]
        [TestCase("F LOOPI", "FD 1C D0 D1 10", new uint[] { 0x40C00000, 0x40D00000, 0x0 }, 'F', 0x40D00000u, true, 5u, "")]
        [TestCase("F LOOPI", "FD 1C D0 D1 10", new uint[] { 0x40D00000, 0x40D00000, 0x0 }, 'F', 0x40E00000u, false, 5u, "")]
        [TestCase("F LOOPI", "FD 1C D0 D1 10", new uint[] { 0xC0400000, 0x40D00000, 0x0 }, 'F', 0x0u, true, 5u, "Z")]
        [TestCase("F LOOPI", "FD 21 D0 D1 00 10", new uint[] { 0x40A00000, 0x40D00000, 0x0 }, 'F', 0x40C00000u, true, 6u, "")]
        [TestCase("F LOOPI", "FD 21 D0 D1 00 10", new uint[] { 0x40C00000, 0x40D00000, 0x0 }, 'F', 0x40D00000u, true, 6u, "")]
        [TestCase("F LOOPI", "FD 21 D0 D1 00 10", new uint[] { 0x40D00000, 0x40D00000, 0x0 }, 'F', 0x40E00000u, false, 6u, "")]
        [TestCase("F LOOPI", "FD 21 D0 D1 00 10", new uint[] { 0xC0400000, 0x40D00000, 0x0 }, 'F', 0x0u, true, 6u, "Z")]
        [TestCase("F LOOPD", "FD 26 D0 D1 10", new uint[] { 0x40D00000, 0x40A00000, 0x0 }, 'F', 0x40C00000u, true, 5u, "")]
        [TestCase("F LOOPD", "FD 26 D0 D1 10", new uint[] { 0x40C00000, 0x40A00000, 0x0 }, 'F', 0x40A00000u, true, 5u, "")]
        [TestCase("F LOOPD", "FD 26 D0 D1 10", new uint[] { 0x40A00000, 0x40A00000, 0x0 }, 'F', 0x40800000u, false, 5u, "")]
        [TestCase("F LOOPD", "FD 26 D0 D1 10", new uint[] { 0x0, 0x0, 0x0 }, 'F', 0xC0400000u, false, 5u, "S")]
        [TestCase("F LOOPD", "FD 2B D0 D1 00 10", new uint[] { 0x40D00000, 0x40A00000, 0x0 }, 'F', 0x40C00000u, true, 6u, "")]
        [TestCase("F LOOPD", "FD 2B D0 D1 00 10", new uint[] { 0x40C00000, 0x40A00000, 0x0 }, 'F', 0x40A00000u, true, 6u, "")]
        [TestCase("F LOOPD", "FD 2B D0 D1 00 10", new uint[] { 0x40A00000, 0x40A00000, 0x0 }, 'F', 0x40800000u, false, 6u, "")]
        [TestCase("F LOOPD", "FD 2B D0 D1 00 10", new uint[] { 0x0, 0x0, 0x0 }, 'F', 0xC0400000u, false, 6u, "S")]
        [TestCase("F LOOP", "FD 30 D0 D1 D2 10", new uint[] { 0x40A00000, 0x40800000, 0x40D00000 }, 'F', 0x40D00000u, true, 6u, "")]
        [TestCase("F LOOP", "FD 30 D0 D1 D2 10", new uint[] { 0x40C00000, 0x40800000, 0x40D00000 }, 'F', 0x40E00000u, false, 6u, "")]
        [TestCase("F LOOP", "FD 30 D0 D1 D2 10", new uint[] { 0x40D00000, 0xC0800000, 0x40A00000 }, 'F', 0x40A00000u, true, 6u, "")]
        [TestCase("F LOOP", "FD 30 D0 D1 D2 10", new uint[] { 0x40C00000, 0xC0800000, 0x40A00000 }, 'F', 0x40800000u, false, 6u, "")]
        [TestCase("F LOOP", "FD 35 D0 D1 D2 00 10", new uint[] { 0x40A00000, 0x40800000, 0x40D00000 }, 'F', 0x40D00000u, true, 7u, "")]
        [TestCase("F LOOP", "FD 35 D0 D1 D2 00 10", new uint[] { 0x40C00000, 0x40800000, 0x40D00000 }, 'F', 0x40E00000u, false, 7u, "")]
        [TestCase("F LOOP", "FD 35 D0 D1 D2 00 10", new uint[] { 0x40D00000, 0xC0800000, 0x40A00000 }, 'F', 0x40A00000u, true, 7u, "")]
        [TestCase("F LOOP", "FD 35 D0 D1 D2 00 10", new uint[] { 0x40C00000, 0xC0800000, 0x40A00000 }, 'F', 0x40800000u, false, 7u, "")]
        [TestCase("D LOOPI", "FD 1D D0 D1 10", new uint[] { 0x40A00000, 0x40D00000, 0x0 }, 'F', 0x40C00000u, true, 5u, "")]
        [TestCase("D LOOPI", "FD 1D D0 D1 10", new uint[] { 0x40C00000, 0x40D00000, 0x0 }, 'F', 0x40D00000u, true, 5u, "")]
        [TestCase("D LOOPI", "FD 1D D0 D1 10", new uint[] { 0x40D00000, 0x40D00000, 0x0 }, 'F', 0x40E00000u, false, 5u, "")]
        [TestCase("D LOOPI", "FD 1D D0 D1 10", new uint[] { 0xC0400000, 0x40D00000, 0x0 }, 'F', 0x0u, true, 5u, "Z")]
        [TestCase("D LOOPI", "FD 22 D0 D1 00 10", new uint[] { 0x40A00000, 0x40D00000, 0x0 }, 'F', 0x40C00000u, true, 6u, "")]
        [TestCase("D LOOPI", "FD 22 D0 D1 00 10", new uint[] { 0x40C00000, 0x40D00000, 0x0 }, 'F', 0x40D00000u, true, 6u, "")]
        [TestCase("D LOOPI", "FD 22 D0 D1 00 10", new uint[] { 0x40D00000, 0x40D00000, 0x0 }, 'F', 0x40E00000u, false, 6u, "")]
        [TestCase("D LOOPI", "FD 22 D0 D1 00 10", new uint[] { 0xC0400000, 0x40D00000, 0x0 }, 'F', 0x0u, true, 6u, "Z")]
        [TestCase("D LOOPD", "FD 27 D0 D1 10", new uint[] { 0x40D00000, 0x40A00000, 0x0 }, 'F', 0x40C00000u, true, 5u, "")]
        [TestCase("D LOOPD", "FD 27 D0 D1 10", new uint[] { 0x40C00000, 0x40A00000, 0x0 }, 'F', 0x40A00000u, true, 5u, "")]
        [TestCase("D LOOPD", "FD 27 D0 D1 10", new uint[] { 0x40A00000, 0x40A00000, 0x0 }, 'F', 0x40800000u, false, 5u, "")]
        [TestCase("D LOOPD", "FD 27 D0 D1 10", new uint[] { 0x0, 0x0, 0x0 }, 'F', 0xC0400000u, false, 5u, "S")]
        [TestCase("D LOOPD", "FD 2C D0 D1 00 10", new uint[] { 0x40D00000, 0x40A00000, 0x0 }, 'F', 0x40C00000u, true, 6u, "")]
        [TestCase("D LOOPD", "FD 2C D0 D1 00 10", new uint[] { 0x40C00000, 0x40A00000, 0x0 }, 'F', 0x40A00000u, true, 6u, "")]
        [TestCase("D LOOPD", "FD 2C D0 D1 00 10", new uint[] { 0x40A00000, 0x40A00000, 0x0 }, 'F', 0x40800000u, false, 6u, "")]
        [TestCase("D LOOPD", "FD 2C D0 D1 00 10", new uint[] { 0x0, 0x0, 0x0 }, 'F', 0xC0400000u, false, 6u, "S")]
        [TestCase("D LOOP", "FD 31 D0 D1 D2 10", new uint[] { 0x40A00000, 0x40800000, 0x40D00000 }, 'F', 0x40D00000u, true, 6u, "")]
        [TestCase("D LOOP", "FD 31 D0 D1 D2 10", new uint[] { 0x40C00000, 0x40800000, 0x40D00000 }, 'F', 0x40E00000u, false, 6u, "")]
        [TestCase("D LOOP", "FD 31 D0 D1 D2 10", new uint[] { 0x40D00000, 0xC0800000, 0x40A00000 }, 'F', 0x40A00000u, true, 6u, "")]
        [TestCase("D LOOP", "FD 31 D0 D1 D2 10", new uint[] { 0x40C00000, 0xC0800000, 0x40A00000 }, 'F', 0x40800000u, false, 6u, "")]
        [TestCase("D LOOP", "FD 36 D0 D1 D2 00 10", new uint[] { 0x40A00000, 0x40800000, 0x40D00000 }, 'F', 0x40D00000u, true, 7u, "")]
        [TestCase("D LOOP", "FD 36 D0 D1 D2 00 10", new uint[] { 0x40C00000, 0x40800000, 0x40D00000 }, 'F', 0x40E00000u, false, 7u, "")]
        [TestCase("D LOOP", "FD 36 D0 D1 D2 00 10", new uint[] { 0x40D00000, 0xC0800000, 0x40A00000 }, 'F', 0x40A00000u, true, 7u, "")]
        [TestCase("D LOOP", "FD 36 D0 D1 D2 00 10", new uint[] { 0x40C00000, 0xC0800000, 0x40A00000 }, 'F', 0x40800000u, false, 7u, "")]
        public void Loop(string name, string code, uint[] registers, char kind, uint index, bool jumps, uint length, string flags)
        {
            byte[] bytes = Convert.FromHexString(code.Replace(" ", ""));
            string expected = $"{index:X8} {(jumps ? Target : OracleRunner.Program + length):X8} {flags}";
            for (int status = 0; status < 2; status++)
            {
                OracleState seed = Seed(status == 0 ? 0 : 15);
                registers.CopyTo(kind == 'I' ? seed.X : seed.A, 0);
                OracleState micro = OracleRunner.RunMicroOnly(bytes, seed, null, null, out _);
                OracleState ordinary = OracleRunner.RunFunctionalOnly(bytes, seed, null, null, out _);
                Assert.Multiple(() =>
                {
                    Assert.That(Text(micro, kind), Is.EqualTo(expected), $"{name} on the microcode, status {status}");
                    Assert.That(Text(ordinary, kind), Is.EqualTo(expected), $"{name} on the ordinary processor, status {status}");
                });
            }
        }

        /// <summary>
        /// A jump with a displacement of 16, with every combination of Z, C, S and K. The status bits stay as they are.
        /// </summary>
        /// <param name="code">
        /// The bytes of the instruction.
        /// </param>
        /// <param name="length">
        /// The length of the instruction.
        /// </param>
        /// <param name="condition">
        /// The condition as the manual writes it in 13.3.
        /// </param>
        [TestCase("C4 10", 2u, "Z")]
        [TestCase("C5 00 10", 3u, "Z")]
        [TestCase("C6 10", 2u, "-Z")]
        [TestCase("C7 00 10", 3u, "-Z")]
        [TestCase("C8 10", 2u, "-S AND -Z")]
        [TestCase("C9 00 10", 3u, "-S AND -Z")]
        [TestCase("CA 10", 2u, "S")]
        [TestCase("CB 00 10", 3u, "S")]
        [TestCase("CC 10", 2u, "-S")]
        [TestCase("CD 00 10", 3u, "-S")]
        [TestCase("CE 10", 2u, "S OR Z")]
        [TestCase("CF 00 10", 3u, "S OR Z")]
        [TestCase("D0 10", 2u, "K")]
        [TestCase("D1 00 10", 3u, "K")]
        [TestCase("D2 10", 2u, "-K")]
        [TestCase("D3 00 10", 3u, "-K")]
        [TestCase("D4 10", 2u, "C AND -Z")]
        [TestCase("D5 00 10", 3u, "C AND -Z")]
        [TestCase("D6 10", 2u, "C")]
        [TestCase("D7 00 10", 3u, "C")]
        [TestCase("D8 10", 2u, "-C")]
        [TestCase("D9 00 10", 3u, "-C")]
        [TestCase("DA 10", 2u, "-C OR Z")]
        [TestCase("DB 00 10", 3u, "-C OR Z")]
        [TestCase("FC 7B 05 10", 4u, "Z")]
        [TestCase("FC 7B 06 10", 4u, "C")]
        [TestCase("FC 7B 07 10", 4u, "S")]
        [TestCase("FC 7B 08 10", 4u, "K")]
        [TestCase("FD 64 05 00 10", 5u, "Z")]
        [TestCase("FD 64 06 00 10", 5u, "C")]
        [TestCase("FD 64 07 00 10", 5u, "S")]
        [TestCase("FD 64 08 00 10", 5u, "K")]
        [TestCase("FD 65 05 10", 4u, "-Z")]
        [TestCase("FD 65 06 10", 4u, "-C")]
        [TestCase("FD 65 07 10", 4u, "-S")]
        [TestCase("FD 65 08 10", 4u, "-K")]
        [TestCase("FC 84 05 00 10", 5u, "-Z")]
        [TestCase("FC 84 06 00 10", 5u, "-C")]
        [TestCase("FC 84 07 00 10", 5u, "-S")]
        [TestCase("FC 84 08 00 10", 5u, "-K")]
        [TestCase("C0 10", 2u, "always")]
        [TestCase("C1 00 10", 3u, "always")]
        [TestCase("C2 00 00 00 10", 5u, "always")]
        public void Jump(string code, uint length, string condition)
        {
            byte[] bytes = Convert.FromHexString(code.Replace(" ", ""));
            Assert.Multiple(() =>
            {
                for (int status = 0; status < 16; status++)
                {
                    bool jumps = IsTrue(condition, status);
                    string expected = $"{(jumps ? Target : OracleRunner.Program + length):X8} {status}";
                    OracleState micro = OracleRunner.RunMicroOnly(bytes, Seed(status), null, null, out _);
                    OracleState ordinary = OracleRunner.RunFunctionalOnly(bytes, Seed(status), null, null, out _);
                    Assert.That($"{micro.P:X8} {Status(micro)}", Is.EqualTo(expected), $"{condition} on the microcode, status {status}");
                    Assert.That($"{ordinary.P:X8} {Status(ordinary)}", Is.EqualTo(expected), $"{condition} on the ordinary processor, status {status}");
                }
            });
        }

        private static bool IsTrue(string condition, int status)
        {
            bool z = (status & 1) != 0;
            bool c = (status & 2) != 0;
            bool s = (status & 4) != 0;
            bool k = (status & 8) != 0;
            return condition switch
            {
                "always" => true,
                "Z" => z,
                "-Z" => !z,
                "C" => c,
                "-C" => !c,
                "S" => s,
                "-S" => !s,
                "K" => k,
                "-K" => !k,
                "-S AND -Z" => !s && !z,
                "S OR Z" => s || z,
                "C AND -Z" => c && !z,
                "-C OR Z" => !c || z,
                _ => throw new ArgumentException(condition),
            };
        }

        private static OracleState Seed(int status)
        {
            OracleState seed = new OracleState();
            seed.Zro = status & 1;
            seed.Cry = (status >> 1) & 1;
            seed.Sgn = (status >> 2) & 1;
            seed.K = (status >> 3) & 1;
            return seed;
        }

        private static int Status(OracleState end) => end.Zro | (end.Cry << 1) | (end.Sgn << 2) | (end.K << 3);

        private static string Text(OracleState end, char kind)
        {
            uint index = kind == 'I' ? end.X[0] : end.A[0];
            return $"{index:X8} {end.P:X8} " + (end.Zro != 0 ? "Z" : "") + (end.Cry != 0 ? "C" : "") + (end.Sgn != 0 ? "S" : "") + (end.Ovfl != 0 ? "O" : "");
        }
    }
}
