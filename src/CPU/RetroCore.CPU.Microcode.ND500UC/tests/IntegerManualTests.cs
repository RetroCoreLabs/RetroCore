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
    /// Whole-number instructions against ND-05.009.4, chapters 10 and 11. The answers are worked out by hand and not taken from either processor, so a fault that both have shows.
    /// </summary>
    /// <remarks>
    /// Z, C, S and O are the data status bits of 6.5.1. Bits that an instruction does not list are reset, and a subtraction is an addition of the two's complement: carry is set when
    /// nothing was borrowed. A byte or halfword leaves zeros in the upper part of the register (7.4), and what was there before does not count.
    /// ABS of the lowest number differs from the manual, which lists 0 as the sign: the result is still the lowest number, and 001147B saves the sign of that result.
    /// </remarks>
    [TestFixture]
    public class IntegerManualTests
    {
        /// <summary>
        /// An instruction with one result. Each case runs with the status bits all 0 and all 1 before it, except a carry that counts.
        /// </summary>
        /// <param name="name">
        /// The name of the instruction, for the report.
        /// </param>
        /// <param name="code">
        /// The bytes of the instruction.
        /// </param>
        /// <param name="first">
        /// The contents of R1.
        /// </param>
        /// <param name="second">
        /// The contents of R2.
        /// </param>
        /// <param name="destination">
        /// The register with the result, 0 for R1.
        /// </param>
        /// <param name="result">
        /// The result.
        /// </param>
        /// <param name="flags">
        /// The status bits that are set afterwards.
        /// </param>
        /// <param name="carry">
        /// The carry before the instruction, or -1 when it does not count.
        /// </param>
        [TestCase("W +", "54 D1", 0xFFFFFFFFu, 0x1u, 0, 0x0u, "ZC", -1)]
        [TestCase("W +", "54 D1", 0x7FFFFFFFu, 0x1u, 0, 0x80000000u, "SO", -1)]
        [TestCase("W +", "54 D1", 0x80000000u, 0x80000000u, 0, 0x0u, "ZCO", -1)]
        [TestCase("W +", "54 D1", 0xFFFFFFFFu, 0xFFFFFFFFu, 0, 0xFFFFFFFEu, "CS", -1)]
        [TestCase("W +", "54 D1", 0x1u, 0x2u, 0, 0x3u, "", -1)]
        [TestCase("H +", "FC 38 D1", 0xAABBFFFFu, 0x11220001u, 0, 0x0u, "ZC", -1)]
        [TestCase("H +", "FC 38 D1", 0xAABB7FFFu, 0x11220001u, 0, 0x8000u, "SO", -1)]
        [TestCase("H +", "FC 38 D1", 0xAABB8000u, 0x11228000u, 0, 0x0u, "ZCO", -1)]
        [TestCase("H +", "FC 38 D1", 0xAABBFFFFu, 0x1122FFFFu, 0, 0xFFFEu, "CS", -1)]
        [TestCase("H +", "FC 38 D1", 0xAABB0001u, 0x11220002u, 0, 0x3u, "", -1)]
        [TestCase("BY +", "FC 34 D1", 0xAABBCCFFu, 0x11223301u, 0, 0x0u, "ZC", -1)]
        [TestCase("BY +", "FC 34 D1", 0xAABBCC7Fu, 0x11223301u, 0, 0x80u, "SO", -1)]
        [TestCase("BY +", "FC 34 D1", 0xAABBCC80u, 0x11223380u, 0, 0x0u, "ZCO", -1)]
        [TestCase("BY +", "FC 34 D1", 0xAABBCCFFu, 0x112233FFu, 0, 0xFEu, "CS", -1)]
        [TestCase("BY +", "FC 34 D1", 0xAABBCC01u, 0x11223302u, 0, 0x3u, "", -1)]
        [TestCase("W ADD2", "53 D0 D1", 0xFFFFFFFFu, 0x1u, 0, 0x0u, "ZC", -1)]
        [TestCase("W ADD2", "53 D0 D1", 0x7FFFFFFFu, 0x1u, 0, 0x80000000u, "SO", -1)]
        [TestCase("W ADD2", "53 D0 D1", 0x80000000u, 0x80000000u, 0, 0x0u, "ZCO", -1)]
        [TestCase("W ADD2", "53 D0 D1", 0xFFFFFFFFu, 0xFFFFFFFFu, 0, 0xFFFFFFFEu, "CS", -1)]
        [TestCase("W ADD2", "53 D0 D1", 0x1u, 0x2u, 0, 0x3u, "", -1)]
        [TestCase("H ADD2", "FC 54 D0 D1", 0xAABBFFFFu, 0x11220001u, 0, 0x0u, "ZC", -1)]
        [TestCase("H ADD2", "FC 54 D0 D1", 0xAABB7FFFu, 0x11220001u, 0, 0x8000u, "SO", -1)]
        [TestCase("H ADD2", "FC 54 D0 D1", 0xAABB8000u, 0x11228000u, 0, 0x0u, "ZCO", -1)]
        [TestCase("H ADD2", "FC 54 D0 D1", 0xAABBFFFFu, 0x1122FFFFu, 0, 0xFFFEu, "CS", -1)]
        [TestCase("H ADD2", "FC 54 D0 D1", 0xAABB0001u, 0x11220002u, 0, 0x3u, "", -1)]
        [TestCase("BY ADD2", "FC 17 D0 D1", 0xAABBCCFFu, 0x11223301u, 0, 0x0u, "ZC", -1)]
        [TestCase("BY ADD2", "FC 17 D0 D1", 0xAABBCC7Fu, 0x11223301u, 0, 0x80u, "SO", -1)]
        [TestCase("BY ADD2", "FC 17 D0 D1", 0xAABBCC80u, 0x11223380u, 0, 0x0u, "ZCO", -1)]
        [TestCase("BY ADD2", "FC 17 D0 D1", 0xAABBCCFFu, 0x112233FFu, 0, 0xFEu, "CS", -1)]
        [TestCase("BY ADD2", "FC 17 D0 D1", 0xAABBCC01u, 0x11223302u, 0, 0x3u, "", -1)]
        [TestCase("W ADD3", "FC 69 D0 D1 D2", 0xFFFFFFFFu, 0x1u, 2, 0x0u, "ZC", -1)]
        [TestCase("W ADD3", "FC 69 D0 D1 D2", 0x7FFFFFFFu, 0x1u, 2, 0x80000000u, "SO", -1)]
        [TestCase("W ADD3", "FC 69 D0 D1 D2", 0x80000000u, 0x80000000u, 2, 0x0u, "ZCO", -1)]
        [TestCase("W ADD3", "FC 69 D0 D1 D2", 0xFFFFFFFFu, 0xFFFFFFFFu, 2, 0xFFFFFFFEu, "CS", -1)]
        [TestCase("W ADD3", "FC 69 D0 D1 D2", 0x1u, 0x2u, 2, 0x3u, "", -1)]
        [TestCase("H ADD3", "FC 68 D0 D1 D2", 0xAABBFFFFu, 0x11220001u, 2, 0x0u, "ZC", -1)]
        [TestCase("H ADD3", "FC 68 D0 D1 D2", 0xAABB7FFFu, 0x11220001u, 2, 0x8000u, "SO", -1)]
        [TestCase("H ADD3", "FC 68 D0 D1 D2", 0xAABB8000u, 0x11228000u, 2, 0x0u, "ZCO", -1)]
        [TestCase("H ADD3", "FC 68 D0 D1 D2", 0xAABBFFFFu, 0x1122FFFFu, 2, 0xFFFEu, "CS", -1)]
        [TestCase("H ADD3", "FC 68 D0 D1 D2", 0xAABB0001u, 0x11220002u, 2, 0x3u, "", -1)]
        [TestCase("BY ADD3", "FC 67 D0 D1 D2", 0xAABBCCFFu, 0x11223301u, 2, 0x0u, "ZC", -1)]
        [TestCase("BY ADD3", "FC 67 D0 D1 D2", 0xAABBCC7Fu, 0x11223301u, 2, 0x80u, "SO", -1)]
        [TestCase("BY ADD3", "FC 67 D0 D1 D2", 0xAABBCC80u, 0x11223380u, 2, 0x0u, "ZCO", -1)]
        [TestCase("BY ADD3", "FC 67 D0 D1 D2", 0xAABBCCFFu, 0x112233FFu, 2, 0xFEu, "CS", -1)]
        [TestCase("BY ADD3", "FC 67 D0 D1 D2", 0xAABBCC01u, 0x11223302u, 2, 0x3u, "", -1)]
        [TestCase("W -", "60 D1", 0x5u, 0x5u, 0, 0x0u, "ZC", -1)]
        [TestCase("W -", "60 D1", 0x3u, 0x5u, 0, 0xFFFFFFFEu, "S", -1)]
        [TestCase("W -", "60 D1", 0x80000000u, 0x1u, 0, 0x7FFFFFFFu, "CO", -1)]
        [TestCase("W -", "60 D1", 0x7FFFFFFFu, 0xFFFFFFFFu, 0, 0x80000000u, "SO", -1)]
        [TestCase("W -", "60 D1", 0x5u, 0x3u, 0, 0x2u, "C", -1)]
        [TestCase("H -", "FC 40 D1", 0xAABB0005u, 0x11220005u, 0, 0x0u, "ZC", -1)]
        [TestCase("H -", "FC 40 D1", 0xAABB0003u, 0x11220005u, 0, 0xFFFEu, "S", -1)]
        [TestCase("H -", "FC 40 D1", 0xAABB8000u, 0x11220001u, 0, 0x7FFFu, "CO", -1)]
        [TestCase("H -", "FC 40 D1", 0xAABB7FFFu, 0x1122FFFFu, 0, 0x8000u, "SO", -1)]
        [TestCase("H -", "FC 40 D1", 0xAABB0005u, 0x11220003u, 0, 0x2u, "C", -1)]
        [TestCase("BY -", "FC 3C D1", 0xAABBCC05u, 0x11223305u, 0, 0x0u, "ZC", -1)]
        [TestCase("BY -", "FC 3C D1", 0xAABBCC03u, 0x11223305u, 0, 0xFEu, "S", -1)]
        [TestCase("BY -", "FC 3C D1", 0xAABBCC80u, 0x11223301u, 0, 0x7Fu, "CO", -1)]
        [TestCase("BY -", "FC 3C D1", 0xAABBCC7Fu, 0x112233FFu, 0, 0x80u, "SO", -1)]
        [TestCase("BY -", "FC 3C D1", 0xAABBCC05u, 0x11223303u, 0, 0x2u, "C", -1)]
        [TestCase("W SUB2", "E0 D0 D1", 0x5u, 0x5u, 0, 0x0u, "ZC", -1)]
        [TestCase("W SUB2", "E0 D0 D1", 0x3u, 0x5u, 0, 0xFFFFFFFEu, "S", -1)]
        [TestCase("W SUB2", "E0 D0 D1", 0x80000000u, 0x1u, 0, 0x7FFFFFFFu, "CO", -1)]
        [TestCase("W SUB2", "E0 D0 D1", 0x7FFFFFFFu, 0xFFFFFFFFu, 0, 0x80000000u, "SO", -1)]
        [TestCase("W SUB2", "E0 D0 D1", 0x5u, 0x3u, 0, 0x2u, "C", -1)]
        [TestCase("H SUB2", "FC 59 D0 D1", 0xAABB0005u, 0x11220005u, 0, 0x0u, "ZC", -1)]
        [TestCase("H SUB2", "FC 59 D0 D1", 0xAABB0003u, 0x11220005u, 0, 0xFFFEu, "S", -1)]
        [TestCase("H SUB2", "FC 59 D0 D1", 0xAABB8000u, 0x11220001u, 0, 0x7FFFu, "CO", -1)]
        [TestCase("H SUB2", "FC 59 D0 D1", 0xAABB7FFFu, 0x1122FFFFu, 0, 0x8000u, "SO", -1)]
        [TestCase("H SUB2", "FC 59 D0 D1", 0xAABB0005u, 0x11220003u, 0, 0x2u, "C", -1)]
        [TestCase("BY SUB2", "FC 58 D0 D1", 0xAABBCC05u, 0x11223305u, 0, 0x0u, "ZC", -1)]
        [TestCase("BY SUB2", "FC 58 D0 D1", 0xAABBCC03u, 0x11223305u, 0, 0xFEu, "S", -1)]
        [TestCase("BY SUB2", "FC 58 D0 D1", 0xAABBCC80u, 0x11223301u, 0, 0x7Fu, "CO", -1)]
        [TestCase("BY SUB2", "FC 58 D0 D1", 0xAABBCC7Fu, 0x112233FFu, 0, 0x80u, "SO", -1)]
        [TestCase("BY SUB2", "FC 58 D0 D1", 0xAABBCC05u, 0x11223303u, 0, 0x2u, "C", -1)]
        [TestCase("W SUB3", "FC 6E D0 D1 D2", 0x5u, 0x5u, 2, 0x0u, "ZC", -1)]
        [TestCase("W SUB3", "FC 6E D0 D1 D2", 0x3u, 0x5u, 2, 0xFFFFFFFEu, "S", -1)]
        [TestCase("W SUB3", "FC 6E D0 D1 D2", 0x80000000u, 0x1u, 2, 0x7FFFFFFFu, "CO", -1)]
        [TestCase("W SUB3", "FC 6E D0 D1 D2", 0x7FFFFFFFu, 0xFFFFFFFFu, 2, 0x80000000u, "SO", -1)]
        [TestCase("W SUB3", "FC 6E D0 D1 D2", 0x5u, 0x3u, 2, 0x2u, "C", -1)]
        [TestCase("H SUB3", "FC 6D D0 D1 D2", 0xAABB0005u, 0x11220005u, 2, 0x0u, "ZC", -1)]
        [TestCase("H SUB3", "FC 6D D0 D1 D2", 0xAABB0003u, 0x11220005u, 2, 0xFFFEu, "S", -1)]
        [TestCase("H SUB3", "FC 6D D0 D1 D2", 0xAABB8000u, 0x11220001u, 2, 0x7FFFu, "CO", -1)]
        [TestCase("H SUB3", "FC 6D D0 D1 D2", 0xAABB7FFFu, 0x1122FFFFu, 2, 0x8000u, "SO", -1)]
        [TestCase("H SUB3", "FC 6D D0 D1 D2", 0xAABB0005u, 0x11220003u, 2, 0x2u, "C", -1)]
        [TestCase("BY SUB3", "FC 6C D0 D1 D2", 0xAABBCC05u, 0x11223305u, 2, 0x0u, "ZC", -1)]
        [TestCase("BY SUB3", "FC 6C D0 D1 D2", 0xAABBCC03u, 0x11223305u, 2, 0xFEu, "S", -1)]
        [TestCase("BY SUB3", "FC 6C D0 D1 D2", 0xAABBCC80u, 0x11223301u, 2, 0x7Fu, "CO", -1)]
        [TestCase("BY SUB3", "FC 6C D0 D1 D2", 0xAABBCC7Fu, 0x112233FFu, 2, 0x80u, "SO", -1)]
        [TestCase("BY SUB3", "FC 6C D0 D1 D2", 0xAABBCC05u, 0x11223303u, 2, 0x2u, "C", -1)]
        [TestCase("W COMP", "34 D1", 0x5u, 0x5u, 0, 0x5u, "ZC", -1)]
        [TestCase("W COMP", "34 D1", 0x3u, 0x5u, 0, 0x3u, "S", -1)]
        [TestCase("W COMP", "34 D1", 0x80000000u, 0x1u, 0, 0x80000000u, "CS", -1)]
        [TestCase("W COMP", "34 D1", 0x7FFFFFFFu, 0xFFFFFFFFu, 0, 0x7FFFFFFFu, "", -1)]
        [TestCase("W COMP", "34 D1", 0x5u, 0x3u, 0, 0x5u, "C", -1)]
        [TestCase("H COMP", "FC 1C D1", 0xAABB0005u, 0x11220005u, 0, 0xAABB0005u, "ZC", -1)]
        [TestCase("H COMP", "FC 1C D1", 0xAABB0003u, 0x11220005u, 0, 0xAABB0003u, "S", -1)]
        [TestCase("H COMP", "FC 1C D1", 0xAABB8000u, 0x11220001u, 0, 0xAABB8000u, "CS", -1)]
        [TestCase("H COMP", "FC 1C D1", 0xAABB7FFFu, 0x1122FFFFu, 0, 0xAABB7FFFu, "", -1)]
        [TestCase("H COMP", "FC 1C D1", 0xAABB0005u, 0x11220003u, 0, 0xAABB0005u, "C", -1)]
        [TestCase("BY COMP", "30 D1", 0xAABBCC05u, 0x11223305u, 0, 0xAABBCC05u, "ZC", -1)]
        [TestCase("BY COMP", "30 D1", 0xAABBCC03u, 0x11223305u, 0, 0xAABBCC03u, "S", -1)]
        [TestCase("BY COMP", "30 D1", 0xAABBCC80u, 0x11223301u, 0, 0xAABBCC80u, "CS", -1)]
        [TestCase("BY COMP", "30 D1", 0xAABBCC7Fu, 0x112233FFu, 0, 0xAABBCC7Fu, "", -1)]
        [TestCase("BY COMP", "30 D1", 0xAABBCC05u, 0x11223303u, 0, 0xAABBCC05u, "C", -1)]
        [TestCase("W COMP2", "2E D0 D1", 0x5u, 0x5u, 0, 0x5u, "ZC", -1)]
        [TestCase("W COMP2", "2E D0 D1", 0x3u, 0x5u, 0, 0x3u, "S", -1)]
        [TestCase("W COMP2", "2E D0 D1", 0x80000000u, 0x1u, 0, 0x80000000u, "CS", -1)]
        [TestCase("W COMP2", "2E D0 D1", 0x7FFFFFFFu, 0xFFFFFFFFu, 0, 0x7FFFFFFFu, "", -1)]
        [TestCase("W COMP2", "2E D0 D1", 0x5u, 0x3u, 0, 0x5u, "C", -1)]
        [TestCase("H COMP2", "FC 16 D0 D1", 0xAABB0005u, 0x11220005u, 0, 0xAABB0005u, "ZC", -1)]
        [TestCase("H COMP2", "FC 16 D0 D1", 0xAABB0003u, 0x11220005u, 0, 0xAABB0003u, "S", -1)]
        [TestCase("H COMP2", "FC 16 D0 D1", 0xAABB8000u, 0x11220001u, 0, 0xAABB8000u, "CS", -1)]
        [TestCase("H COMP2", "FC 16 D0 D1", 0xAABB7FFFu, 0x1122FFFFu, 0, 0xAABB7FFFu, "", -1)]
        [TestCase("H COMP2", "FC 16 D0 D1", 0xAABB0005u, 0x11220003u, 0, 0xAABB0005u, "C", -1)]
        [TestCase("BY COMP2", "2D D0 D1", 0xAABBCC05u, 0x11223305u, 0, 0xAABBCC05u, "ZC", -1)]
        [TestCase("BY COMP2", "2D D0 D1", 0xAABBCC03u, 0x11223305u, 0, 0xAABBCC03u, "S", -1)]
        [TestCase("BY COMP2", "2D D0 D1", 0xAABBCC80u, 0x11223301u, 0, 0xAABBCC80u, "CS", -1)]
        [TestCase("BY COMP2", "2D D0 D1", 0xAABBCC7Fu, 0x112233FFu, 0, 0xAABBCC7Fu, "", -1)]
        [TestCase("BY COMP2", "2D D0 D1", 0xAABBCC05u, 0x11223303u, 0, 0xAABBCC05u, "C", -1)]
        [TestCase("W TEST", "44 D0", 0x0u, 0x0u, 0, 0x0u, "ZC", -1)]
        [TestCase("W TEST", "44 D0", 0x80000000u, 0x0u, 0, 0x80000000u, "CS", -1)]
        [TestCase("W TEST", "44 D0", 0x1u, 0x0u, 0, 0x1u, "C", -1)]
        [TestCase("H TEST", "43 D0", 0xAABB0000u, 0x0u, 0, 0xAABB0000u, "ZC", -1)]
        [TestCase("H TEST", "43 D0", 0xAABB8000u, 0x0u, 0, 0xAABB8000u, "CS", -1)]
        [TestCase("H TEST", "43 D0", 0xAABB0001u, 0x0u, 0, 0xAABB0001u, "C", -1)]
        [TestCase("BY TEST", "42 D0", 0xAABBCC00u, 0x0u, 0, 0xAABBCC00u, "ZC", -1)]
        [TestCase("BY TEST", "42 D0", 0xAABBCC80u, 0x0u, 0, 0xAABBCC80u, "CS", -1)]
        [TestCase("BY TEST", "42 D0", 0xAABBCC01u, 0x0u, 0, 0xAABBCC01u, "C", -1)]
        [TestCase("W NEG", "90", 0x0u, 0x0u, 0, 0x0u, "ZC", -1)]
        [TestCase("W NEG", "90", 0x1u, 0x0u, 0, 0xFFFFFFFFu, "S", -1)]
        [TestCase("W NEG", "90", 0x80000000u, 0x0u, 0, 0x80000000u, "SO", -1)]
        [TestCase("W NEG", "90", 0xFFFFFFFFu, 0x0u, 0, 0x1u, "", -1)]
        [TestCase("H NEG", "FE 0C", 0xAABB0000u, 0x0u, 0, 0x0u, "ZC", -1)]
        [TestCase("H NEG", "FE 0C", 0xAABB0001u, 0x0u, 0, 0xFFFFu, "S", -1)]
        [TestCase("H NEG", "FE 0C", 0xAABB8000u, 0x0u, 0, 0x8000u, "SO", -1)]
        [TestCase("H NEG", "FE 0C", 0xAABBFFFFu, 0x0u, 0, 0x1u, "", -1)]
        [TestCase("BY NEG", "FE 08", 0xAABBCC00u, 0x0u, 0, 0x0u, "ZC", -1)]
        [TestCase("BY NEG", "FE 08", 0xAABBCC01u, 0x0u, 0, 0xFFu, "S", -1)]
        [TestCase("BY NEG", "FE 08", 0xAABBCC80u, 0x0u, 0, 0x80u, "SO", -1)]
        [TestCase("BY NEG", "FE 08", 0xAABBCCFFu, 0x0u, 0, 0x1u, "", -1)]
        [TestCase("W INV", "98", 0x0u, 0x0u, 0, 0xFFFFFFFFu, "S", -1)]
        [TestCase("W INV", "98", 0xFFFFFFFFu, 0x0u, 0, 0x0u, "Z", -1)]
        [TestCase("W INV", "98", 0x80000000u, 0x0u, 0, 0x7FFFFFFFu, "", -1)]
        [TestCase("H INV", "FE 18", 0xAABB0000u, 0x0u, 0, 0xFFFFu, "S", -1)]
        [TestCase("H INV", "FE 18", 0xAABBFFFFu, 0x0u, 0, 0x0u, "Z", -1)]
        [TestCase("H INV", "FE 18", 0xAABB8000u, 0x0u, 0, 0x7FFFu, "", -1)]
        [TestCase("BY INV", "FE 14", 0xAABBCC00u, 0x0u, 0, 0xFFu, "S", -1)]
        [TestCase("BY INV", "FE 14", 0xAABBCCFFu, 0x0u, 0, 0x0u, "Z", -1)]
        [TestCase("BY INV", "FE 14", 0xAABBCC80u, 0x0u, 0, 0x7Fu, "", -1)]
        [TestCase("W ABS", "FF 08", 0x0u, 0x0u, 0, 0x0u, "Z", -1)]
        [TestCase("W ABS", "FF 08", 0xFFFFFFFFu, 0x0u, 0, 0x1u, "", -1)]
        [TestCase("W ABS", "FF 08", 0x5u, 0x0u, 0, 0x5u, "", -1)]
        [TestCase("W ABS", "FF 08", 0x80000000u, 0x0u, 0, 0x80000000u, "SO", -1)]
        [TestCase("H ABS", "FF 04", 0xAABB0000u, 0x0u, 0, 0x0u, "Z", -1)]
        [TestCase("H ABS", "FF 04", 0xAABBFFFFu, 0x0u, 0, 0x1u, "", -1)]
        [TestCase("H ABS", "FF 04", 0xAABB0005u, 0x0u, 0, 0x5u, "", -1)]
        [TestCase("H ABS", "FF 04", 0xAABB8000u, 0x0u, 0, 0x8000u, "SO", -1)]
        [TestCase("BY ABS", "FF 00", 0xAABBCC00u, 0x0u, 0, 0x0u, "Z", -1)]
        [TestCase("BY ABS", "FF 00", 0xAABBCCFFu, 0x0u, 0, 0x1u, "", -1)]
        [TestCase("BY ABS", "FF 00", 0xAABBCC05u, 0x0u, 0, 0x5u, "", -1)]
        [TestCase("BY ABS", "FF 00", 0xAABBCC80u, 0x0u, 0, 0x80u, "SO", -1)]
        [TestCase("W INCR", "4F D0", 0xFFFFFFFFu, 0x0u, 0, 0x0u, "ZC", -1)]
        [TestCase("W INCR", "4F D0", 0x7FFFFFFFu, 0x0u, 0, 0x80000000u, "SO", -1)]
        [TestCase("W INCR", "4F D0", 0x1u, 0x0u, 0, 0x2u, "", -1)]
        [TestCase("H INCR", "4E D0", 0xAABBFFFFu, 0x0u, 0, 0x0u, "ZC", -1)]
        [TestCase("H INCR", "4E D0", 0xAABB7FFFu, 0x0u, 0, 0x8000u, "SO", -1)]
        [TestCase("H INCR", "4E D0", 0xAABB0001u, 0x0u, 0, 0x2u, "", -1)]
        [TestCase("BY INCR", "FC 8A D0", 0xAABBCCFFu, 0x0u, 0, 0x0u, "ZC", -1)]
        [TestCase("BY INCR", "FC 8A D0", 0xAABBCC7Fu, 0x0u, 0, 0x80u, "SO", -1)]
        [TestCase("BY INCR", "FC 8A D0", 0xAABBCC01u, 0x0u, 0, 0x2u, "", -1)]
        [TestCase("W DECR", "51 D0", 0x0u, 0x0u, 0, 0xFFFFFFFFu, "S", -1)]
        [TestCase("W DECR", "51 D0", 0x1u, 0x0u, 0, 0x0u, "ZC", -1)]
        [TestCase("W DECR", "51 D0", 0x80000000u, 0x0u, 0, 0x7FFFFFFFu, "CO", -1)]
        [TestCase("H DECR", "FC 8D D0", 0xAABB0000u, 0x0u, 0, 0xFFFFu, "S", -1)]
        [TestCase("H DECR", "FC 8D D0", 0xAABB0001u, 0x0u, 0, 0x0u, "ZC", -1)]
        [TestCase("H DECR", "FC 8D D0", 0xAABB8000u, 0x0u, 0, 0x7FFFu, "CO", -1)]
        [TestCase("BY DECR", "FC 8C D0", 0xAABBCC00u, 0x0u, 0, 0xFFu, "S", -1)]
        [TestCase("BY DECR", "FC 8C D0", 0xAABBCC01u, 0x0u, 0, 0x0u, "ZC", -1)]
        [TestCase("BY DECR", "FC 8C D0", 0xAABBCC80u, 0x0u, 0, 0x7Fu, "CO", -1)]
        [TestCase("W STZ", "4A D0", 0x5u, 0x0u, 0, 0x0u, "Z", -1)]
        [TestCase("H STZ", "49 D0", 0xAABB0005u, 0x0u, 0, 0x0u, "Z", -1)]
        [TestCase("BY STZ", "48 D0", 0xAABBCC05u, 0x0u, 0, 0x0u, "Z", -1)]
        [TestCase("W SET1", "4D D0", 0x0u, 0x0u, 0, 0x1u, "", -1)]
        [TestCase("W SET1", "4D D0", 0xFFFFFFFFu, 0x0u, 0, 0x1u, "", -1)]
        [TestCase("H SET1", "FC 88 D0", 0xAABB0000u, 0x0u, 0, 0x1u, "", -1)]
        [TestCase("H SET1", "FC 88 D0", 0xAABBFFFFu, 0x0u, 0, 0x1u, "", -1)]
        [TestCase("BY SET1", "FC 87 D0", 0xAABBCC00u, 0x0u, 0, 0x1u, "", -1)]
        [TestCase("BY SET1", "FC 87 D0", 0xAABBCCFFu, 0x0u, 0, 0x1u, "", -1)]
        [TestCase("W CLR", "84", 0x5u, 0x0u, 0, 0x0u, "Z", -1)]
        [TestCase("W AND", "E4 D1", 0x5u, 0x2u, 0, 0x0u, "Z", -1)]
        [TestCase("W AND", "E4 D1", 0xFFFFFFFFu, 0x80000000u, 0, 0x80000000u, "S", -1)]
        [TestCase("W AND", "E4 D1", 0x7u, 0x3u, 0, 0x3u, "", -1)]
        [TestCase("H AND", "FC 94 D1", 0xAABB0005u, 0x11220002u, 0, 0x0u, "Z", -1)]
        [TestCase("H AND", "FC 94 D1", 0xAABBFFFFu, 0x11228000u, 0, 0x8000u, "S", -1)]
        [TestCase("H AND", "FC 94 D1", 0xAABB0007u, 0x11220003u, 0, 0x3u, "", -1)]
        [TestCase("BY AND", "FC 90 D1", 0xAABBCC05u, 0x11223302u, 0, 0x0u, "Z", -1)]
        [TestCase("BY AND", "FC 90 D1", 0xAABBCCFFu, 0x11223380u, 0, 0x80u, "S", -1)]
        [TestCase("BY AND", "FC 90 D1", 0xAABBCC07u, 0x11223303u, 0, 0x3u, "", -1)]
        [TestCase("W OR", "A0 D1", 0x0u, 0x0u, 0, 0x0u, "Z", -1)]
        [TestCase("W OR", "A0 D1", 0x1u, 0x80000000u, 0, 0x80000001u, "S", -1)]
        [TestCase("W OR", "A0 D1", 0x4u, 0x3u, 0, 0x7u, "", -1)]
        [TestCase("H OR", "FC 9C D1", 0xAABB0000u, 0x11220000u, 0, 0x0u, "Z", -1)]
        [TestCase("H OR", "FC 9C D1", 0xAABB0001u, 0x11228000u, 0, 0x8001u, "S", -1)]
        [TestCase("H OR", "FC 9C D1", 0xAABB0004u, 0x11220003u, 0, 0x7u, "", -1)]
        [TestCase("BY OR", "FC 98 D1", 0xAABBCC00u, 0x11223300u, 0, 0x0u, "Z", -1)]
        [TestCase("BY OR", "FC 98 D1", 0xAABBCC01u, 0x11223380u, 0, 0x81u, "S", -1)]
        [TestCase("BY OR", "FC 98 D1", 0xAABBCC04u, 0x11223303u, 0, 0x7u, "", -1)]
        [TestCase("W XOR", "A4 D1", 0x5u, 0x5u, 0, 0x0u, "Z", -1)]
        [TestCase("W XOR", "A4 D1", 0x1u, 0x80000000u, 0, 0x80000001u, "S", -1)]
        [TestCase("W XOR", "A4 D1", 0x7u, 0x2u, 0, 0x5u, "", -1)]
        [TestCase("H XOR", "FC A4 D1", 0xAABB0005u, 0x11220005u, 0, 0x0u, "Z", -1)]
        [TestCase("H XOR", "FC A4 D1", 0xAABB0001u, 0x11228000u, 0, 0x8001u, "S", -1)]
        [TestCase("H XOR", "FC A4 D1", 0xAABB0007u, 0x11220002u, 0, 0x5u, "", -1)]
        [TestCase("BY XOR", "FC A0 D1", 0xAABBCC05u, 0x11223305u, 0, 0x0u, "Z", -1)]
        [TestCase("BY XOR", "FC A0 D1", 0xAABBCC01u, 0x11223380u, 0, 0x81u, "S", -1)]
        [TestCase("BY XOR", "FC A0 D1", 0xAABBCC07u, 0x11223302u, 0, 0x5u, "", -1)]
        [TestCase("W SHL", "FC AA D0 D1", 0x1u, 0x1Fu, 0, 0x80000000u, "S", -1)]
        [TestCase("W SHL", "FC AA D0 D1", 0x80000000u, 0x1u, 0, 0x0u, "Z", -1)]
        [TestCase("W SHL", "FC AA D0 D1", 0x80000000u, 0xE1u, 0, 0x1u, "", -1)]
        [TestCase("W SHL", "FC AA D0 D1", 0x80000000u, 0x0u, 0, 0x80000000u, "S", -1)]
        [TestCase("W SHA", "FC AD D0 D1", 0x80000000u, 0xE1u, 0, 0xFFFFFFFFu, "S", -1)]
        [TestCase("W SHA", "FC AD D0 D1", 0x40000000u, 0xFFu, 0, 0x20000000u, "", -1)]
        [TestCase("W SHA", "FC AD D0 D1", 0x1u, 0xFFu, 0, 0x0u, "Z", -1)]
        [TestCase("W SHR", "FC B0 D0 D1", 0x80000000u, 0x1u, 0, 0x1u, "", -1)]
        [TestCase("W SHR", "FC B0 D0 D1", 0x1u, 0xFFu, 0, 0x80000000u, "S", -1)]
        [TestCase("W SHR", "FC B0 D0 D1", 0x0u, 0x3u, 0, 0x0u, "Z", -1)]
        [TestCase("H SHL", "FC A9 D0 D1", 0xAABB0001u, 0xFu, 0, 0x8000u, "S", -1)]
        [TestCase("H SHL", "FC A9 D0 D1", 0xAABB8000u, 0x1u, 0, 0x0u, "Z", -1)]
        [TestCase("H SHL", "FC A9 D0 D1", 0xAABB8000u, 0xF1u, 0, 0x1u, "", -1)]
        [TestCase("H SHL", "FC A9 D0 D1", 0xAABB8000u, 0x0u, 0, 0x8000u, "S", -1)]
        [TestCase("H SHA", "FC AC D0 D1", 0xAABB8000u, 0xF1u, 0, 0xFFFFu, "S", -1)]
        [TestCase("H SHA", "FC AC D0 D1", 0xAABB4000u, 0xFFu, 0, 0x2000u, "", -1)]
        [TestCase("H SHA", "FC AC D0 D1", 0xAABB0001u, 0xFFu, 0, 0x0u, "Z", -1)]
        [TestCase("H SHR", "FC AF D0 D1", 0xAABB8000u, 0x1u, 0, 0x1u, "", -1)]
        [TestCase("H SHR", "FC AF D0 D1", 0xAABB0001u, 0xFFu, 0, 0x8000u, "S", -1)]
        [TestCase("H SHR", "FC AF D0 D1", 0xAABB0000u, 0x3u, 0, 0x0u, "Z", -1)]
        [TestCase("BY SHL", "FC A8 D0 D1", 0xAABBCC01u, 0x7u, 0, 0x80u, "S", -1)]
        [TestCase("BY SHL", "FC A8 D0 D1", 0xAABBCC80u, 0x1u, 0, 0x0u, "Z", -1)]
        [TestCase("BY SHL", "FC A8 D0 D1", 0xAABBCC80u, 0xF9u, 0, 0x1u, "", -1)]
        [TestCase("BY SHL", "FC A8 D0 D1", 0xAABBCC80u, 0x0u, 0, 0x80u, "S", -1)]
        [TestCase("BY SHA", "FC AB D0 D1", 0xAABBCC80u, 0xF9u, 0, 0xFFu, "S", -1)]
        [TestCase("BY SHA", "FC AB D0 D1", 0xAABBCC40u, 0xFFu, 0, 0x20u, "", -1)]
        [TestCase("BY SHA", "FC AB D0 D1", 0xAABBCC01u, 0xFFu, 0, 0x0u, "Z", -1)]
        [TestCase("BY SHR", "FC AE D0 D1", 0xAABBCC80u, 0x1u, 0, 0x1u, "", -1)]
        [TestCase("BY SHR", "FC AE D0 D1", 0xAABBCC01u, 0xFFu, 0, 0x80u, "S", -1)]
        [TestCase("BY SHR", "FC AE D0 D1", 0xAABBCC00u, 0x3u, 0, 0x0u, "Z", -1)]
        [TestCase("W *", "6C D1", 0x3u, 0x5u, 0, 0xFu, "", -1)]
        [TestCase("W *", "6C D1", 0xFFFFFFFFu, 0x5u, 0, 0xFFFFFFFBu, "S", -1)]
        [TestCase("W *", "6C D1", 0x0u, 0x7u, 0, 0x0u, "Z", -1)]
        [TestCase("W *", "6C D1", 0x80000000u, 0xFFFFFFFFu, 0, 0x80000000u, "SO", -1)]
        [TestCase("W *", "6C D1", 0x80000000u, 0x2u, 0, 0x0u, "ZO", -1)]
        [TestCase("H *", "FC 48 D1", 0xAABB0003u, 0x11220005u, 0, 0xFu, "", -1)]
        [TestCase("H *", "FC 48 D1", 0xAABBFFFFu, 0x11220005u, 0, 0xFFFBu, "S", -1)]
        [TestCase("H *", "FC 48 D1", 0xAABB0000u, 0x11220007u, 0, 0x0u, "Z", -1)]
        [TestCase("H *", "FC 48 D1", 0xAABB8000u, 0x1122FFFFu, 0, 0x8000u, "SO", -1)]
        [TestCase("H *", "FC 48 D1", 0xAABB8000u, 0x11220002u, 0, 0x0u, "ZO", -1)]
        [TestCase("BY *", "FC 44 D1", 0xAABBCC03u, 0x11223305u, 0, 0xFu, "", -1)]
        [TestCase("BY *", "FC 44 D1", 0xAABBCCFFu, 0x11223305u, 0, 0xFBu, "S", -1)]
        [TestCase("BY *", "FC 44 D1", 0xAABBCC00u, 0x11223307u, 0, 0x0u, "Z", -1)]
        [TestCase("BY *", "FC 44 D1", 0xAABBCC80u, 0x112233FFu, 0, 0x80u, "SO", -1)]
        [TestCase("BY *", "FC 44 D1", 0xAABBCC80u, 0x11223302u, 0, 0x0u, "ZO", -1)]
        [TestCase("W /", "78 D1", 0x7u, 0xFFFFFFFEu, 0, 0xFFFFFFFDu, "S", -1)]
        [TestCase("W /", "78 D1", 0x1u, 0x2u, 0, 0x0u, "Z", -1)]
        [TestCase("W /", "78 D1", 0xFFFFFFF9u, 0x2u, 0, 0xFFFFFFFDu, "S", -1)]
        [TestCase("W /", "78 D1", 0x7u, 0x2u, 0, 0x3u, "", -1)]
        [TestCase("H /", "FC 50 D1", 0xAABB0007u, 0x1122FFFEu, 0, 0xFFFDu, "S", -1)]
        [TestCase("H /", "FC 50 D1", 0xAABB0001u, 0x11220002u, 0, 0x0u, "Z", -1)]
        [TestCase("H /", "FC 50 D1", 0xAABBFFF9u, 0x11220002u, 0, 0xFFFDu, "S", -1)]
        [TestCase("H /", "FC 50 D1", 0xAABB0007u, 0x11220002u, 0, 0x3u, "", -1)]
        [TestCase("BY /", "FC 4C D1", 0xAABBCC07u, 0x112233FEu, 0, 0xFDu, "S", -1)]
        [TestCase("BY /", "FC 4C D1", 0xAABBCC01u, 0x11223302u, 0, 0x0u, "Z", -1)]
        [TestCase("BY /", "FC 4C D1", 0xAABBCCF9u, 0x11223302u, 0, 0xFDu, "S", -1)]
        [TestCase("BY /", "FC 4C D1", 0xAABBCC07u, 0x11223302u, 0, 0x3u, "", -1)]
        [TestCase("W ADDC", "FE 40 D1", 0xFFFFFFFFu, 0x0u, 0, 0x0u, "ZC", 1)]
        [TestCase("W ADDC", "FE 40 D1", 0x7FFFFFFFu, 0x0u, 0, 0x80000000u, "SO", 1)]
        [TestCase("W ADDC", "FE 40 D1", 0x1u, 0x2u, 0, 0x4u, "", 1)]
        [TestCase("W ADDC", "FE 40 D1", 0x1u, 0x2u, 0, 0x3u, "", 0)]
        [TestCase("W ADDC", "FE 40 D1", 0xFFFFFFFFu, 0xFFFFFFFFu, 0, 0xFFFFFFFFu, "CS", 1)]
        [TestCase("W SUBC", "FE 44 D1", 0x5u, 0x5u, 0, 0x0u, "ZC", 1)]
        [TestCase("W SUBC", "FE 44 D1", 0x5u, 0x5u, 0, 0xFFFFFFFFu, "S", 0)]
        [TestCase("W SUBC", "FE 44 D1", 0x80000000u, 0x1u, 0, 0x7FFFFFFFu, "CO", 1)]
        [TestCase("W SUBC", "FE 44 D1", 0x5u, 0x3u, 0, 0x1u, "C", 0)]
        [TestCase("W INVC", "FF 10", 0x0u, 0x0u, 0, 0x0u, "ZC", 1)]
        [TestCase("W INVC", "FF 10", 0x0u, 0x0u, 0, 0xFFFFFFFFu, "S", 0)]
        [TestCase("W INVC", "FF 10", 0x80000000u, 0x0u, 0, 0x80000000u, "SO", 1)]
        [TestCase("W INVC", "FF 10", 0xFFFFFFFFu, 0x0u, 0, 0x0u, "Z", 0)]
        [TestCase("W INVC", "FF 10", 0xFFFFFFFFu, 0x0u, 0, 0x1u, "", 1)]
        public void OneResult(string name, string code, uint first, uint second, int destination, uint result, string flags, int carry)
        {
            for (int before = 0; before < 2; before++)
            {
                OracleState seed = Seed(first, second, before, carry);
                OracleState micro = OracleRunner.RunMicroOnly(Bytes(code), seed, null, null, out _);
                OracleState ordinary = OracleRunner.RunFunctionalOnly(Bytes(code), seed, null, null, out _);
                Assert.Multiple(() =>
                {
                    Check($"{name} on the microcode, status {before}", micro, destination, result, flags);
                    Check($"{name} on the ordinary processor, status {before}", ordinary, destination, result, flags);
                });
            }
        }

        /// <summary>
        /// An instruction that leaves its result in R3 and the upper half or the remainder in R4.
        /// </summary>
        /// <param name="name">
        /// The name of the instruction, for the report.
        /// </param>
        /// <param name="code">
        /// The bytes of the instruction.
        /// </param>
        /// <param name="first">
        /// The contents of R1.
        /// </param>
        /// <param name="second">
        /// The contents of R2.
        /// </param>
        /// <param name="result">
        /// The product or the quotient.
        /// </param>
        /// <param name="rest">
        /// The upper half of the product, or the remainder.
        /// </param>
        /// <param name="flags">
        /// The status bits that are set afterwards.
        /// </param>
        [TestCase("W MUL4", "FC 2B D0 D1 D2", 0x3u, 0x5u, 0xFu, 0x0u, "")]
        [TestCase("W MUL4", "FC 2B D0 D1 D2", 0x80000000u, 0x2u, 0x0u, 0xFFFFFFFFu, "ZO")]
        [TestCase("W MUL4", "FC 2B D0 D1 D2", 0xFFFFFFFFu, 0x5u, 0xFFFFFFFBu, 0xFFFFFFFFu, "S")]
        [TestCase("W MUL4", "FC 2B D0 D1 D2", 0x80000000u, 0x80000000u, 0x0u, 0x40000000u, "ZO")]
        [TestCase("H MUL4", "FC 27 D0 D1 D2", 0xAABB0003u, 0x11220005u, 0xFu, 0x0u, "")]
        [TestCase("H MUL4", "FC 27 D0 D1 D2", 0xAABB8000u, 0x11220002u, 0x0u, 0xFFFFu, "ZO")]
        [TestCase("H MUL4", "FC 27 D0 D1 D2", 0xAABBFFFFu, 0x11220005u, 0xFFFBu, 0xFFFFu, "S")]
        [TestCase("H MUL4", "FC 27 D0 D1 D2", 0xAABB8000u, 0x11228000u, 0x0u, 0x4000u, "ZO")]
        [TestCase("BY MUL4", "FC 23 D0 D1 D2", 0xAABBCC03u, 0x11223305u, 0xFu, 0x0u, "")]
        [TestCase("BY MUL4", "FC 23 D0 D1 D2", 0xAABBCC80u, 0x11223302u, 0x0u, 0xFFu, "ZO")]
        [TestCase("BY MUL4", "FC 23 D0 D1 D2", 0xAABBCCFFu, 0x11223305u, 0xFBu, 0xFFu, "S")]
        [TestCase("BY MUL4", "FC 23 D0 D1 D2", 0xAABBCC80u, 0x11223380u, 0x0u, 0x40u, "ZO")]
        [TestCase("W DIV4", "FC 7F D0 D1 D2", 0x7u, 0x2u, 0x3u, 0x1u, "")]
        [TestCase("W DIV4", "FC 7F D0 D1 D2", 0xFFFFFFF9u, 0x2u, 0xFFFFFFFDu, 0xFFFFFFFFu, "S")]
        [TestCase("W DIV4", "FC 7F D0 D1 D2", 0x1u, 0x2u, 0x0u, 0x1u, "Z")]
        [TestCase("W DIV4", "FC 7F D0 D1 D2", 0x7u, 0xFFFFFFFEu, 0xFFFFFFFDu, 0x1u, "S")]
        [TestCase("H DIV4", "FC 33 D0 D1 D2", 0xAABB0007u, 0x11220002u, 0x3u, 0x1u, "")]
        [TestCase("H DIV4", "FC 33 D0 D1 D2", 0xAABBFFF9u, 0x11220002u, 0xFFFDu, 0xFFFFu, "S")]
        [TestCase("H DIV4", "FC 33 D0 D1 D2", 0xAABB0001u, 0x11220002u, 0x0u, 0x1u, "Z")]
        [TestCase("H DIV4", "FC 33 D0 D1 D2", 0xAABB0007u, 0x1122FFFEu, 0xFFFDu, 0x1u, "S")]
        [TestCase("BY DIV4", "FC 2F D0 D1 D2", 0xAABBCC07u, 0x11223302u, 0x3u, 0x1u, "")]
        [TestCase("BY DIV4", "FC 2F D0 D1 D2", 0xAABBCCF9u, 0x11223302u, 0xFDu, 0xFFu, "S")]
        [TestCase("BY DIV4", "FC 2F D0 D1 D2", 0xAABBCC01u, 0x11223302u, 0x0u, 0x1u, "Z")]
        [TestCase("BY DIV4", "FC 2F D0 D1 D2", 0xAABBCC07u, 0x112233FEu, 0xFDu, 0x1u, "S")]
        [TestCase("W UMUL", "FC 83 D0 D1 D2", 0xFFFFFFFFu, 0xFFFFFFFFu, 0x1u, 0xFFFFFFFEu, "O")]
        [TestCase("W UMUL", "FC 83 D0 D1 D2", 0xFFFFFFFFu, 0x1u, 0xFFFFFFFFu, 0x0u, "S")]
        [TestCase("W UMUL", "FC 83 D0 D1 D2", 0x10000u, 0x10000u, 0x0u, 0x1u, "ZO")]
        [TestCase("W UMUL", "FC 83 D0 D1 D2", 0x0u, 0x5u, 0x0u, 0x0u, "Z")]
        [TestCase("W UDIV", "FE 4B D0 D1 D2", 0xFFFFFFFFu, 0x2u, 0x7FFFFFFFu, 0x1u, "")]
        [TestCase("W UDIV", "FE 4B D0 D1 D2", 0xFFFFFFFFu, 0x1u, 0xFFFFFFFFu, 0x0u, "S")]
        [TestCase("W UDIV", "FE 4B D0 D1 D2", 0x1u, 0x2u, 0x0u, 0x1u, "Z")]
        [TestCase("W UDIV", "FE 4B D0 D1 D2", 0x7u, 0x80000000u, 0x0u, 0x7u, "Z")]
        public void ResultAndRest(string name, string code, uint first, uint second, uint result, uint rest, string flags)
        {
            for (int before = 0; before < 2; before++)
            {
                OracleState seed = Seed(first, second, before, -1);
                OracleState micro = OracleRunner.RunMicroOnly(Bytes(code), seed, null, null, out _);
                OracleState ordinary = OracleRunner.RunFunctionalOnly(Bytes(code), seed, null, null, out _);
                Assert.Multiple(() =>
                {
                    Check($"{name} on the microcode", micro, 2, result, flags);
                    Assert.That(micro.X[3], Is.EqualTo(rest), $"{name} on the microcode: R4");
                    Check($"{name} on the ordinary processor", ordinary, 2, result, flags);
                    Assert.That(ordinary.X[3], Is.EqualTo(rest), $"{name} on the ordinary processor: R4");
                });
            }
        }

        private static OracleState Seed(uint first, uint second, int before, int carry)
        {
            OracleState seed = new OracleState();
            seed.X[0] = first;
            seed.X[1] = second;
            seed.X[2] = 0x11223344;
            seed.X[3] = 0x55667788;
            seed.Zro = before;
            seed.Sgn = before;
            seed.Ovfl = before;
            seed.Cry = carry < 0 ? before : carry;
            return seed;
        }

        private static byte[] Bytes(string code) => Convert.FromHexString(code.Replace(" ", ""));

        private static void Check(string what, OracleState end, int destination, uint result, string flags)
        {
            string set = (end.Zro != 0 ? "Z" : "") + (end.Cry != 0 ? "C" : "") + (end.Sgn != 0 ? "S" : "") + (end.Ovfl != 0 ? "O" : "");
            Assert.That($"{end.X[destination]:X8} {set}", Is.EqualTo($"{result:X8} {flags}"), what);
        }
    }
}
