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
    /// Addresses, index checks, chains, block moves, the flag and the special registers against ND-05.009.4, 15.1, 15.4 to 15.12 and chapter 16. The answers are worked out by hand
    /// and not taken from either processor.
    /// </summary>
    [TestFixture]
    public class MiscellaneousManualTests
    {
        private const uint Base = 0x6000;
        private const uint Record = 0x2222;
        private const uint Block = 0x3000;

        /// <summary>
        /// Instructions with one result, with the status bits all 0 and all 1 before them. K counts only where the manual names it.
        /// </summary>
        /// <remarks>
        /// LADDR, RLADDR and BLADDR save the sign of the address too (word 003007B and the words like it), although the manual names only Z.
        /// </remarks>
        /// <param name="name">
        /// The name of the instruction, for the report.
        /// </param>
        /// <param name="code">
        /// The bytes of the instructions.
        /// </param>
        /// <param name="registers">
        /// The first three registers. The upper halves of the floating registers hold the same bits, and the lower half of the second has the bits of the third.
        /// </param>
        /// <param name="kind">
        /// The register of the result: I integer, F the upper half of a floating register and E the lower half.
        /// </param>
        /// <param name="result">
        /// The first register afterwards.
        /// </param>
        /// <param name="record">
        /// The record register afterwards.
        /// </param>
        /// <param name="local">
        /// The base register afterwards.
        /// </param>
        /// <param name="flags">
        /// The status bits that are set afterwards, of K, Z, C, S and O.
        /// </param>
        /// <param name="instructions">
        /// The number of instructions.
        /// </param>
        [TestCase("BI LADDR, indexed", "FE 20 D6 08", new uint[] { 0x11111111, 0x0, 0x10 }, 'I', 0x600Au, 0x2222u, 0x6000u, "", 1)]
        [TestCase("BI RLADDR, indexed", "FC 55 D6 08", new uint[] { 0x11111111, 0x0, 0x10 }, 'I', 0x11111111u, 0x600Au, 0x6000u, "", 1)]
        [TestCase("BI BLADDR, indexed", "FC B3 D6 08", new uint[] { 0x11111111, 0x0, 0x10 }, 'I', 0x11111111u, 0x2222u, 0x600Au, "", 1)]
        [TestCase("BI LADDR, indexed", "FE 20 D6 08", new uint[] { 0x11111111, 0x0, 0xFFFFFFF8 }, 'I', 0x6007u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("BI RLADDR, indexed", "FC 55 D6 08", new uint[] { 0x11111111, 0x0, 0xFFFFFFF8 }, 'I', 0x11111111u, 0x6007u, 0x6000u, "", 1)]
        [TestCase("BI BLADDR, indexed", "FC B3 D6 08", new uint[] { 0x11111111, 0x0, 0xFFFFFFF8 }, 'I', 0x11111111u, 0x2222u, 0x6007u, "", 1)]
        [TestCase("BI LADDR", "FE 20 C4 00 00 00 00", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "Z", 1)]
        [TestCase("BI RLADDR", "FC 55 C4 00 00 00 00", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x11111111u, 0x0u, 0x6000u, "Z", 1)]
        [TestCase("BI BLADDR", "FC B3 C4 00 00 00 00", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x11111111u, 0x2222u, 0x0u, "Z", 1)]
        [TestCase("BI LADDR", "FE 20 C4 80 00 00 10", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x80000010u, 0x2222u, 0x6000u, "S", 1)]
        [TestCase("BI RLADDR", "FC 55 C4 80 00 00 10", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x11111111u, 0x80000010u, 0x6000u, "S", 1)]
        [TestCase("BI BLADDR", "FC B3 C4 80 00 00 10", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x11111111u, 0x2222u, 0x80000010u, "S", 1)]
        [TestCase("BY LADDR, indexed", "FE 24 D6 08", new uint[] { 0x11111111, 0x0, 0x10 }, 'I', 0x6018u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("BY RLADDR, indexed", "FC 5A D6 08", new uint[] { 0x11111111, 0x0, 0x10 }, 'I', 0x11111111u, 0x6018u, 0x6000u, "", 1)]
        [TestCase("BY BLADDR, indexed", "FC BC D6 08", new uint[] { 0x11111111, 0x0, 0x10 }, 'I', 0x11111111u, 0x2222u, 0x6018u, "", 1)]
        [TestCase("BY LADDR, indexed", "FE 24 D6 08", new uint[] { 0x11111111, 0x0, 0xFFFFFFF8 }, 'I', 0x6000u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("BY RLADDR, indexed", "FC 5A D6 08", new uint[] { 0x11111111, 0x0, 0xFFFFFFF8 }, 'I', 0x11111111u, 0x6000u, 0x6000u, "", 1)]
        [TestCase("BY BLADDR, indexed", "FC BC D6 08", new uint[] { 0x11111111, 0x0, 0xFFFFFFF8 }, 'I', 0x11111111u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("BY LADDR", "FE 24 C4 00 00 00 00", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "Z", 1)]
        [TestCase("BY RLADDR", "FC 5A C4 00 00 00 00", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x11111111u, 0x0u, 0x6000u, "Z", 1)]
        [TestCase("BY BLADDR", "FC BC C4 00 00 00 00", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x11111111u, 0x2222u, 0x0u, "Z", 1)]
        [TestCase("BY LADDR", "FE 24 C4 80 00 00 10", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x80000010u, 0x2222u, 0x6000u, "S", 1)]
        [TestCase("BY RLADDR", "FC 5A C4 80 00 00 10", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x11111111u, 0x80000010u, 0x6000u, "S", 1)]
        [TestCase("BY BLADDR", "FC BC C4 80 00 00 10", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x11111111u, 0x2222u, 0x80000010u, "S", 1)]
        [TestCase("H LADDR, indexed", "FE 28 D6 08", new uint[] { 0x11111111, 0x0, 0x10 }, 'I', 0x6028u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("H RLADDR, indexed", "FC B1 D6 08", new uint[] { 0x11111111, 0x0, 0x10 }, 'I', 0x11111111u, 0x6028u, 0x6000u, "", 1)]
        [TestCase("H BLADDR, indexed", "FD 37 D6 08", new uint[] { 0x11111111, 0x0, 0x10 }, 'I', 0x11111111u, 0x2222u, 0x6028u, "", 1)]
        [TestCase("H LADDR, indexed", "FE 28 D6 08", new uint[] { 0x11111111, 0x0, 0xFFFFFFF8 }, 'I', 0x5FF8u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("H RLADDR, indexed", "FC B1 D6 08", new uint[] { 0x11111111, 0x0, 0xFFFFFFF8 }, 'I', 0x11111111u, 0x5FF8u, 0x6000u, "", 1)]
        [TestCase("H BLADDR, indexed", "FD 37 D6 08", new uint[] { 0x11111111, 0x0, 0xFFFFFFF8 }, 'I', 0x11111111u, 0x2222u, 0x5FF8u, "", 1)]
        [TestCase("H LADDR", "FE 28 C4 00 00 00 00", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "Z", 1)]
        [TestCase("H RLADDR", "FC B1 C4 00 00 00 00", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x11111111u, 0x0u, 0x6000u, "Z", 1)]
        [TestCase("H BLADDR", "FD 37 C4 00 00 00 00", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x11111111u, 0x2222u, 0x0u, "Z", 1)]
        [TestCase("H LADDR", "FE 28 C4 80 00 00 10", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x80000010u, 0x2222u, 0x6000u, "S", 1)]
        [TestCase("H RLADDR", "FC B1 C4 80 00 00 10", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x11111111u, 0x80000010u, 0x6000u, "S", 1)]
        [TestCase("H BLADDR", "FD 37 C4 80 00 00 10", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x11111111u, 0x2222u, 0x80000010u, "S", 1)]
        [TestCase("W LADDR, indexed", "FD 3C D6 08", new uint[] { 0x11111111, 0x0, 0x10 }, 'I', 0x6048u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("W RLADDR, indexed", "BE D6 08", new uint[] { 0x11111111, 0x0, 0x10 }, 'I', 0x11111111u, 0x6048u, 0x6000u, "", 1)]
        [TestCase("W BLADDR, indexed", "FD 63 D6 08", new uint[] { 0x11111111, 0x0, 0x10 }, 'I', 0x11111111u, 0x2222u, 0x6048u, "", 1)]
        [TestCase("W LADDR, indexed", "FD 3C D6 08", new uint[] { 0x11111111, 0x0, 0xFFFFFFF8 }, 'I', 0x5FE8u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("W RLADDR, indexed", "BE D6 08", new uint[] { 0x11111111, 0x0, 0xFFFFFFF8 }, 'I', 0x11111111u, 0x5FE8u, 0x6000u, "", 1)]
        [TestCase("W BLADDR, indexed", "FD 63 D6 08", new uint[] { 0x11111111, 0x0, 0xFFFFFFF8 }, 'I', 0x11111111u, 0x2222u, 0x5FE8u, "", 1)]
        [TestCase("W LADDR", "FD 3C C4 00 00 00 00", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "Z", 1)]
        [TestCase("W RLADDR", "BE C4 00 00 00 00", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x11111111u, 0x0u, 0x6000u, "Z", 1)]
        [TestCase("W BLADDR", "FD 63 C4 00 00 00 00", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x11111111u, 0x2222u, 0x0u, "Z", 1)]
        [TestCase("W LADDR", "FD 3C C4 80 00 00 10", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x80000010u, 0x2222u, 0x6000u, "S", 1)]
        [TestCase("W RLADDR", "BE C4 80 00 00 10", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x11111111u, 0x80000010u, 0x6000u, "S", 1)]
        [TestCase("W BLADDR", "FD 63 C4 80 00 00 10", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x11111111u, 0x2222u, 0x80000010u, "S", 1)]
        [TestCase("D LADDR, indexed", "FE 2C D6 08", new uint[] { 0x11111111, 0x0, 0x10 }, 'I', 0x6088u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("D RLADDR, indexed", "FC B2 D6 08", new uint[] { 0x11111111, 0x0, 0x10 }, 'I', 0x11111111u, 0x6088u, 0x6000u, "", 1)]
        [TestCase("D BLADDR, indexed", "FD 38 D6 08", new uint[] { 0x11111111, 0x0, 0x10 }, 'I', 0x11111111u, 0x2222u, 0x6088u, "", 1)]
        [TestCase("D LADDR, indexed", "FE 2C D6 08", new uint[] { 0x11111111, 0x0, 0xFFFFFFF8 }, 'I', 0x5FC8u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("D RLADDR, indexed", "FC B2 D6 08", new uint[] { 0x11111111, 0x0, 0xFFFFFFF8 }, 'I', 0x11111111u, 0x5FC8u, 0x6000u, "", 1)]
        [TestCase("D BLADDR, indexed", "FD 38 D6 08", new uint[] { 0x11111111, 0x0, 0xFFFFFFF8 }, 'I', 0x11111111u, 0x2222u, 0x5FC8u, "", 1)]
        [TestCase("D LADDR", "FE 2C C4 00 00 00 00", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "Z", 1)]
        [TestCase("D RLADDR", "FC B2 C4 00 00 00 00", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x11111111u, 0x0u, 0x6000u, "Z", 1)]
        [TestCase("D BLADDR", "FD 38 C4 00 00 00 00", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x11111111u, 0x2222u, 0x0u, "Z", 1)]
        [TestCase("D LADDR", "FE 2C C4 80 00 00 10", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x80000010u, 0x2222u, 0x6000u, "S", 1)]
        [TestCase("D RLADDR", "FC B2 C4 80 00 00 10", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x11111111u, 0x80000010u, 0x6000u, "S", 1)]
        [TestCase("D BLADDR", "FD 38 C4 80 00 00 10", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x11111111u, 0x2222u, 0x80000010u, "S", 1)]
        [TestCase("BY LIND", "FD 0C D1 01 09", new uint[] { 0x11111111, 0xAABBCC05, 0x0 }, 'I', 0x5u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("BY LIND", "FD 0C D1 3D 03", new uint[] { 0x11111111, 0xAABBCC00, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "Z", 1)]
        [TestCase("BY LIND", "FD 0C D1 3D 03", new uint[] { 0x11111111, 0xAABBCCFE, 0x0 }, 'I', 0xFEu, 0x2222u, 0x6000u, "S", 1)]
        [TestCase("BY LIND", "FD 0C D1 01 09", new uint[] { 0x11111111, 0xAABBCC0A, 0x0 }, 'I', 0xAu, 0x2222u, 0x6000u, "K", 1)]
        [TestCase("BY LIND", "FD 0C D1 01 09", new uint[] { 0x11111111, 0xAABBCC00, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "KZ", 1)]
        [TestCase("BY LIND", "FD 0C D1 3D 03", new uint[] { 0x11111111, 0xAABBCCFB, 0x0 }, 'I', 0xFBu, 0x2222u, 0x6000u, "KS", 1)]
        [TestCase("BY LIND", "FD 0C D1 01 09", new uint[] { 0x11111111, 0xAABBCC01, 0x0 }, 'I', 0x1u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("BY LIND", "FD 0C D1 01 09", new uint[] { 0x11111111, 0xAABBCC09, 0x0 }, 'I', 0x9u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("BY CIND", "FD 14 D1 01 03", new uint[] { 0xAABBCC04, 0xAABBCC03, 0x0 }, 'I', 0xFu, 0x2222u, 0x6000u, "", 1)]
        [TestCase("BY CIND", "FD 14 D1 00 03", new uint[] { 0xAABBCC00, 0xAABBCC00, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "Z", 1)]
        [TestCase("BY CIND", "FD 14 D1 00 03", new uint[] { 0xAABBCCFE, 0xAABBCC01, 0x0 }, 'I', 0xF9u, 0x2222u, 0x6000u, "S", 1)]
        [TestCase("BY CIND", "FD 14 D1 01 03", new uint[] { 0xAABBCC04, 0xAABBCC05, 0x0 }, 'I', 0x11u, 0x2222u, 0x6000u, "K", 1)]
        [TestCase("BY CIND", "FD 14 D1 01 03", new uint[] { 0xAABBCC04, 0xAABBCCFD, 0x0 }, 'I', 0x9u, 0x2222u, 0x6000u, "K", 1)]
        [TestCase("BY CIND, overflow", "FD 14 D1 01 02", new uint[] { 0xAABBCC7F, 0xAABBCC01, 0x0 }, 'I', 0xFFu, 0x2222u, 0x6000u, "SO", 1)]
        [TestCase("H LIND", "FD 10 D1 01 09", new uint[] { 0x11111111, 0xAABB0005, 0x0 }, 'I', 0x5u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("H LIND", "FD 10 D1 3D 03", new uint[] { 0x11111111, 0xAABB0000, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "Z", 1)]
        [TestCase("H LIND", "FD 10 D1 3D 03", new uint[] { 0x11111111, 0xAABBFFFE, 0x0 }, 'I', 0xFFFEu, 0x2222u, 0x6000u, "S", 1)]
        [TestCase("H LIND", "FD 10 D1 01 09", new uint[] { 0x11111111, 0xAABB000A, 0x0 }, 'I', 0xAu, 0x2222u, 0x6000u, "K", 1)]
        [TestCase("H LIND", "FD 10 D1 01 09", new uint[] { 0x11111111, 0xAABB0000, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "KZ", 1)]
        [TestCase("H LIND", "FD 10 D1 3D 03", new uint[] { 0x11111111, 0xAABBFFFB, 0x0 }, 'I', 0xFFFBu, 0x2222u, 0x6000u, "KS", 1)]
        [TestCase("H LIND", "FD 10 D1 01 09", new uint[] { 0x11111111, 0xAABB0001, 0x0 }, 'I', 0x1u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("H LIND", "FD 10 D1 01 09", new uint[] { 0x11111111, 0xAABB0009, 0x0 }, 'I', 0x9u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("H CIND", "FD 18 D1 01 03", new uint[] { 0xAABB0004, 0xAABB0003, 0x0 }, 'I', 0xFu, 0x2222u, 0x6000u, "", 1)]
        [TestCase("H CIND", "FD 18 D1 00 03", new uint[] { 0xAABB0000, 0xAABB0000, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "Z", 1)]
        [TestCase("H CIND", "FD 18 D1 00 03", new uint[] { 0xAABBFFFE, 0xAABB0001, 0x0 }, 'I', 0xFFF9u, 0x2222u, 0x6000u, "S", 1)]
        [TestCase("H CIND", "FD 18 D1 01 03", new uint[] { 0xAABB0004, 0xAABB0005, 0x0 }, 'I', 0x11u, 0x2222u, 0x6000u, "K", 1)]
        [TestCase("H CIND", "FD 18 D1 01 03", new uint[] { 0xAABB0004, 0xAABBFFFD, 0x0 }, 'I', 0x9u, 0x2222u, 0x6000u, "K", 1)]
        [TestCase("H CIND, overflow", "FD 18 D1 01 02", new uint[] { 0xAABB7FFF, 0xAABB0001, 0x0 }, 'I', 0xFFFFu, 0x2222u, 0x6000u, "SO", 1)]
        [TestCase("W LIND", "AC D1 01 09", new uint[] { 0x11111111, 0x5, 0x0 }, 'I', 0x5u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("W LIND", "AC D1 3D 03", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "Z", 1)]
        [TestCase("W LIND", "AC D1 3D 03", new uint[] { 0x11111111, 0xFFFFFFFE, 0x0 }, 'I', 0xFFFFFFFEu, 0x2222u, 0x6000u, "S", 1)]
        [TestCase("W LIND", "AC D1 01 09", new uint[] { 0x11111111, 0xA, 0x0 }, 'I', 0xAu, 0x2222u, 0x6000u, "K", 1)]
        [TestCase("W LIND", "AC D1 01 09", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "KZ", 1)]
        [TestCase("W LIND", "AC D1 3D 03", new uint[] { 0x11111111, 0xFFFFFFFB, 0x0 }, 'I', 0xFFFFFFFBu, 0x2222u, 0x6000u, "KS", 1)]
        [TestCase("W LIND", "AC D1 01 09", new uint[] { 0x11111111, 0x1, 0x0 }, 'I', 0x1u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("W LIND", "AC D1 01 09", new uint[] { 0x11111111, 0x9, 0x0 }, 'I', 0x9u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("W CIND", "B0 D1 01 03", new uint[] { 0x4, 0x3, 0x0 }, 'I', 0xFu, 0x2222u, 0x6000u, "", 1)]
        [TestCase("W CIND", "B0 D1 00 03", new uint[] { 0x0, 0x0, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "Z", 1)]
        [TestCase("W CIND", "B0 D1 00 03", new uint[] { 0xFFFFFFFE, 0x1, 0x0 }, 'I', 0xFFFFFFF9u, 0x2222u, 0x6000u, "S", 1)]
        [TestCase("W CIND", "B0 D1 01 03", new uint[] { 0x4, 0x5, 0x0 }, 'I', 0x11u, 0x2222u, 0x6000u, "K", 1)]
        [TestCase("W CIND", "B0 D1 01 03", new uint[] { 0x4, 0xFFFFFFFD, 0x0 }, 'I', 0x9u, 0x2222u, 0x6000u, "K", 1)]
        [TestCase("W CIND, overflow", "B0 D1 01 02", new uint[] { 0x7FFFFFFF, 0x1, 0x0 }, 'I', 0xFFFFFFFFu, 0x2222u, 0x6000u, "SO", 1)]
        [TestCase("W CHAIN", "FD 6C 44 04 00", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x6010u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("W CHAIN", "FD 6C 44 04 01", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x6100u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("W CHAIN", "FD 6C 44 04 02", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x6200u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("W CHAIN", "FD 6C 44 04 03", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x6200u, 0x2222u, 0x6000u, "K", 1)]
        [TestCase("L := and L =:", "FD 3B D1 FD C0 D0", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "Z", 2)]
        [TestCase("L := and L =:", "FD 3B D1 FD C0 D0", new uint[] { 0x11111111, 0x1234, 0x0 }, 'I', 0x1234u, 0x2222u, 0x6000u, "", 2)]
        [TestCase("L := and L =:", "FD 3B D1 FD C0 D0", new uint[] { 0x11111111, 0x80000000, 0x0 }, 'I', 0x80000000u, 0x2222u, 0x6000u, "S", 2)]
        [TestCase("HL := and HL =:", "FD B7 D1 FD C1 D0", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "Z", 2)]
        [TestCase("HL := and HL =:", "FD B7 D1 FD C1 D0", new uint[] { 0x11111111, 0x1234, 0x0 }, 'I', 0x1234u, 0x2222u, 0x6000u, "", 2)]
        [TestCase("HL := and HL =:", "FD B7 D1 FD C1 D0", new uint[] { 0x11111111, 0x80000000, 0x0 }, 'I', 0x80000000u, 0x2222u, 0x6000u, "S", 2)]
        [TestCase("LL := and LL =:", "FD B8 D1 FD C2 D0", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "Z", 2)]
        [TestCase("LL := and LL =:", "FD B8 D1 FD C2 D0", new uint[] { 0x11111111, 0x1234, 0x0 }, 'I', 0x1234u, 0x2222u, 0x6000u, "", 2)]
        [TestCase("LL := and LL =:", "FD B8 D1 FD C2 D0", new uint[] { 0x11111111, 0x80000000, 0x0 }, 'I', 0x80000000u, 0x2222u, 0x6000u, "S", 2)]
        [TestCase("TOS := and TOS =:", "FD BD D1 FD C9 D0", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "Z", 2)]
        [TestCase("TOS := and TOS =:", "FD BD D1 FD C9 D0", new uint[] { 0x11111111, 0x1234, 0x0 }, 'I', 0x1234u, 0x2222u, 0x6000u, "", 2)]
        [TestCase("TOS := and TOS =:", "FD BD D1 FD C9 D0", new uint[] { 0x11111111, 0x80000000, 0x0 }, 'I', 0x80000000u, 0x2222u, 0x6000u, "S", 2)]
        [TestCase("THA := and THA =:", "FD CA D1 FD CB D0", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "Z", 2)]
        [TestCase("THA := and THA =:", "FD CA D1 FD CB D0", new uint[] { 0x11111111, 0x1234, 0x0 }, 'I', 0x1234u, 0x2222u, 0x6000u, "", 2)]
        [TestCase("THA := and THA =:", "FD CA D1 FD CB D0", new uint[] { 0x11111111, 0x80000000, 0x0 }, 'I', 0x80000000u, 0x2222u, 0x6000u, "S", 2)]
        [TestCase("P =:", "FD 62 D0", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x5000u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("A1 := of a register", "FE 30 D1", new uint[] { 0x11111111, 0x0, 0x0 }, 'F', 0x0u, 0x2222u, 0x6000u, "Z", 1)]
        [TestCase("E1 := of a register", "FE 34 D1", new uint[] { 0x11111111, 0x0, 0x0 }, 'E', 0x0u, 0x2222u, 0x6000u, "Z", 1)]
        [TestCase("A2 =: into a register", "FE 39 D0", new uint[] { 0x11111111, 0x0, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "Z", 1)]
        [TestCase("E2 =: into a register", "FE 3D D0", new uint[] { 0x11111111, 0x7777, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "Z", 1)]
        [TestCase("A1 := of a register", "FE 30 D1", new uint[] { 0x11111111, 0x1234, 0x0 }, 'F', 0x1234u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("E1 := of a register", "FE 34 D1", new uint[] { 0x11111111, 0x1234, 0x0 }, 'E', 0x1234u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("A2 =: into a register", "FE 39 D0", new uint[] { 0x11111111, 0x1234, 0x0 }, 'I', 0x1234u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("E2 =: into a register", "FE 3D D0", new uint[] { 0x11111111, 0x7777, 0x1234 }, 'I', 0x1234u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("A1 := of a register", "FE 30 D1", new uint[] { 0x11111111, 0x80000001, 0x0 }, 'F', 0x80000001u, 0x2222u, 0x6000u, "S", 1)]
        [TestCase("E1 := of a register", "FE 34 D1", new uint[] { 0x11111111, 0x80000001, 0x0 }, 'E', 0x80000001u, 0x2222u, 0x6000u, "S", 1)]
        [TestCase("A2 =: into a register", "FE 39 D0", new uint[] { 0x11111111, 0x80000001, 0x0 }, 'I', 0x80000001u, 0x2222u, 0x6000u, "S", 1)]
        [TestCase("E2 =: into a register", "FE 3D D0", new uint[] { 0x11111111, 0x7777, 0x80000001 }, 'I', 0x80000001u, 0x2222u, 0x6000u, "S", 1)]
        [TestCase("BI RDUS", "FE A0 C1 1B", new uint[] { 0xFFFFFFFF, 0x0, 0x0 }, 'I', 0x1u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("BI RDUS", "FE A0 46", new uint[] { 0xFFFFFFFF, 0x0, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "Z", 1)]
        [TestCase("BY RDUS", "FE A4 46", new uint[] { 0xFFFFFFFF, 0x0, 0x0 }, 'I', 0x80u, 0x2222u, 0x6000u, "S", 1)]
        [TestCase("BY RDUS", "FE A4 45", new uint[] { 0xFFFFFFFF, 0x0, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "Z", 1)]
        [TestCase("BY RDUS", "FE A4 C1 1B", new uint[] { 0xFFFFFFFF, 0x0, 0x0 }, 'I', 0x1u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("H RDUS", "FE A8 46", new uint[] { 0xFFFFFFFF, 0x0, 0x0 }, 'I', 0x80FFu, 0x2222u, 0x6000u, "S", 1)]
        [TestCase("H RDUS", "FE A8 45", new uint[] { 0xFFFFFFFF, 0x0, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "Z", 1)]
        [TestCase("H RDUS", "FE A8 C1 16", new uint[] { 0xFFFFFFFF, 0x0, 0x0 }, 'I', 0x6100u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("W RDUS", "FE AC 46", new uint[] { 0xFFFFFFFF, 0x0, 0x0 }, 'I', 0x80FF8001u, 0x2222u, 0x6000u, "S", 1)]
        [TestCase("W RDUS", "FE AC 45", new uint[] { 0xFFFFFFFF, 0x0, 0x0 }, 'I', 0x6100u, 0x2222u, 0x6000u, "", 1)]
        [TestCase("W RDUS", "FE AC 47", new uint[] { 0xFFFFFFFF, 0x0, 0x0 }, 'I', 0x0u, 0x2222u, 0x6000u, "Z", 1)]
        public void Result(string name, string code, uint[] registers, char kind, uint result, uint record, uint local, string flags, int instructions)
        {
            byte[] bytes = Convert.FromHexString(code.Replace(" ", ""));
            OracleRunner.MemCell[] memory =
            [
                new OracleRunner.MemCell(Base + 0x14, 4, 0x6100), new OracleRunner.MemCell(0x6104, 4, 0x6200), new OracleRunner.MemCell(0x6204, 4, 0),
                new OracleRunner.MemCell(Base + 0x18, 4, 0x80FF8001), new OracleRunner.MemCell(Base + 0x1C, 4, 0),
            ];
            bool namesK = name.Contains("IND", StringComparison.Ordinal);
            string expected = $"{result:X8} {record:X} {local:X} {flags}";
            for (int status = 0; status < 2; status++)
            {
                OracleState seed = Seed(status, namesK ? status : 0);
                registers.CopyTo(seed.X, 0);
                registers.CopyTo(seed.A, 0);
                seed.E[1] = registers[2];
                OracleState micro = OracleRunner.RunMicroOnly(bytes, seed, memory, null, out _, instructions, budgetOverride: 5000);
                OracleState ordinary = OracleRunner.RunFunctionalOnly(bytes, seed, memory, null, out _, instructions);
                Assert.Multiple(() =>
                {
                    Assert.That(Text(micro, kind), Is.EqualTo(expected), $"{name} on the microcode, status {status}");
                    Assert.That(Text(ordinary, kind), Is.EqualTo(expected), $"{name} on the ordinary processor, status {status}");
                });
            }
        }

        /// <summary>
        /// Block moves and TSET. The registers hold <c>abCD</c> and <c>QRSTUVWX</c>.
        /// </summary>
        /// <param name="name">
        /// The name of the instruction, for the report.
        /// </param>
        /// <param name="code">
        /// The bytes of the instruction.
        /// </param>
        /// <param name="after">
        /// The bytes from the start of the block afterwards.
        /// </param>
        /// <param name="flags">
        /// The status bits that are set afterwards.
        /// </param>
        /// <param name="last">
        /// The byte after the first 32, before the instruction.
        /// </param>
        [TestCase("BY BMOVE", "FD 20 C4 00 00 30 00 C4 00003010 02", "4142434445464748494A4B4C4D4E4F5041422E2E2E2E2E2E2E2E2E2E2E2E2E2E", "", 0u)]
        [TestCase("BY BMOVE", "FD 20 C4 00 00 30 00 C4 00003010 00", "4142434445464748494A4B4C4D4E4F502E2E2E2E2E2E2E2E2E2E2E2E2E2E2E2E", "", 0u)]
        [TestCase("BY BMOVE of a register", "FD 20 D0 C4 00003010 02", "4142434445464748494A4B4C4D4E4F5044442E2E2E2E2E2E2E2E2E2E2E2E2E2E", "", 0u)]
        [TestCase("BY BMOVE, overlap upwards", "FD 20 C4 00 00 30 00 C4 00003001 03", "4141424345464748494A4B4C4D4E4F502E2E2E2E2E2E2E2E2E2E2E2E2E2E2E2E", "", 0u)]
        [TestCase("BY BMOVE, overlap downwards", "FD 20 C4 00003001 C4 00003000 03", "4243444445464748494A4B4C4D4E4F502E2E2E2E2E2E2E2E2E2E2E2E2E2E2E2E", "", 0u)]
        [TestCase("H BMOVE", "FE 78 C4 00 00 30 00 C4 00003010 02", "4142434445464748494A4B4C4D4E4F50414243442E2E2E2E2E2E2E2E2E2E2E2E", "", 0u)]
        [TestCase("H BMOVE", "FE 78 C4 00 00 30 00 C4 00003010 00", "4142434445464748494A4B4C4D4E4F502E2E2E2E2E2E2E2E2E2E2E2E2E2E2E2E", "", 0u)]
        [TestCase("H BMOVE of a register", "FE 78 D0 C4 00003010 02", "4142434445464748494A4B4C4D4E4F50434443442E2E2E2E2E2E2E2E2E2E2E2E", "", 0u)]
        [TestCase("H BMOVE, overlap upwards", "FE 78 C4 00 00 30 00 C4 00003002 03", "4142414243444546494A4B4C4D4E4F502E2E2E2E2E2E2E2E2E2E2E2E2E2E2E2E", "", 0u)]
        [TestCase("H BMOVE, overlap downwards", "FE 78 C4 00003002 C4 00003000 03", "4344454647484748494A4B4C4D4E4F502E2E2E2E2E2E2E2E2E2E2E2E2E2E2E2E", "", 0u)]
        [TestCase("W BMOVE", "FE 79 C4 00 00 30 00 C4 00003010 02", "4142434445464748494A4B4C4D4E4F5041424344454647482E2E2E2E2E2E2E2E", "", 0u)]
        [TestCase("W BMOVE", "FE 79 C4 00 00 30 00 C4 00003010 00", "4142434445464748494A4B4C4D4E4F502E2E2E2E2E2E2E2E2E2E2E2E2E2E2E2E", "", 0u)]
        [TestCase("W BMOVE of a register", "FE 79 D0 C4 00003010 02", "4142434445464748494A4B4C4D4E4F5061624344616243442E2E2E2E2E2E2E2E", "", 0u)]
        [TestCase("W BMOVE, overlap upwards", "FE 79 C4 00 00 30 00 C4 00003004 03", "414243444142434445464748494A4B4C2E2E2E2E2E2E2E2E2E2E2E2E2E2E2E2E", "", 0u)]
        [TestCase("W BMOVE, overlap downwards", "FE 79 C4 00003004 C4 00003000 03", "45464748494A4B4C4D4E4F504D4E4F502E2E2E2E2E2E2E2E2E2E2E2E2E2E2E2E", "", 0u)]
        [TestCase("F BMOVE", "FE 7A C4 00 00 30 00 C4 00003010 02", "4142434445464748494A4B4C4D4E4F5041424344454647482E2E2E2E2E2E2E2E", "", 0u)]
        [TestCase("F BMOVE", "FE 7A C4 00 00 30 00 C4 00003010 00", "4142434445464748494A4B4C4D4E4F502E2E2E2E2E2E2E2E2E2E2E2E2E2E2E2E", "", 0u)]
        [TestCase("F BMOVE of a register", "FE 7A D0 C4 00003010 02", "4142434445464748494A4B4C4D4E4F5051525354515253542E2E2E2E2E2E2E2E", "", 0u)]
        [TestCase("F BMOVE, overlap upwards", "FE 7A C4 00 00 30 00 C4 00003004 03", "414243444142434445464748494A4B4C2E2E2E2E2E2E2E2E2E2E2E2E2E2E2E2E", "", 0u)]
        [TestCase("F BMOVE, overlap downwards", "FE 7A C4 00003004 C4 00003000 03", "45464748494A4B4C4D4E4F504D4E4F502E2E2E2E2E2E2E2E2E2E2E2E2E2E2E2E", "", 0u)]
        [TestCase("D BMOVE", "FE 7B C4 00 00 30 00 C4 00003010 02", "4142434445464748494A4B4C4D4E4F504142434445464748494A4B4C4D4E4F50", "", 0u)]
        [TestCase("D BMOVE", "FE 7B C4 00 00 30 00 C4 00003010 00", "4142434445464748494A4B4C4D4E4F502E2E2E2E2E2E2E2E2E2E2E2E2E2E2E2E", "", 0u)]
        [TestCase("D BMOVE of a register", "FE 7B D0 C4 00003010 02", "4142434445464748494A4B4C4D4E4F5051525354555657585152535455565758", "", 0u)]
        [TestCase("D BMOVE, overlap upwards", "FE 7B C4 00 00 30 00 C4 00003008 02", "41424344454647484142434445464748494A4B4C4D4E4F502E2E2E2E2E2E2E2E", "", 0u)]
        [TestCase("D BMOVE, overlap downwards", "FE 7B C4 00003008 C4 00003000 01", "494A4B4C4D4E4F50494A4B4C4D4E4F502E2E2E2E2E2E2E2E2E2E2E2E2E2E2E2E", "", 0u)]
        [TestCase("BY BMOVE of a constant", "FD 20 01 C4 00003010 03", "4142434445464748494A4B4C4D4E4F500101012E2E2E2E2E2E2E2E2E2E2E2E2E", "", 0u)]
        [TestCase("BY TSET", "FD 40 C4 00003020", "4142434445464748494A4B4C4D4E4F502E2E2E2E2E2E2E2E2E2E2E2E2E2E2E2EFF", "Z", 0u)]
        [TestCase("BY TSET", "FD 40 C4 00003020", "4142434445464748494A4B4C4D4E4F502E2E2E2E2E2E2E2E2E2E2E2E2E2E2E2EFF", "S", 128u)]
        [TestCase("BY TSET", "FD 40 C4 00003020", "4142434445464748494A4B4C4D4E4F502E2E2E2E2E2E2E2E2E2E2E2E2E2E2E2EFF", "", 1u)]
        public void Memory(string name, string code, string after, string flags, uint last)
        {
            byte[] bytes = Convert.FromHexString(code.Replace(" ", ""));
            OracleRunner.MemCell[] memory = new OracleRunner.MemCell[33];
            OracleRunner.MemCell[] check = new OracleRunner.MemCell[after.Length / 2];
            for (int i = 0; i < memory.Length; i++)
            {
                memory[i] = new OracleRunner.MemCell(Block + (uint)i, 1, i < 16 ? (uint)('A' + i) : i < 32 ? '.' : last);
            }

            for (int i = 0; i < check.Length; i++)
            {
                check[i] = new OracleRunner.MemCell(Block + (uint)i, 1, 0);
            }

            for (int status = 0; status < 2; status++)
            {
                OracleState seed = Seed(status, 0);
                seed.X[0] = 0x61624344;
                seed.A[0] = 0x51525354;
                seed.E[0] = 0x55565758;
                OracleState micro = OracleRunner.RunMicroOnly(bytes, seed, memory, check, out uint[] microBytes, budgetOverride: 5000);
                OracleState ordinary = OracleRunner.RunFunctionalOnly(bytes, seed, memory, check, out uint[] ordinaryBytes);
                Assert.Multiple(() =>
                {
                    Assert.That($"{Bytes(microBytes)} {Flags(micro)}", Is.EqualTo($"{after} {flags}"), $"{name} on the microcode, status {status}");
                    Assert.That($"{Bytes(ordinaryBytes)} {Flags(ordinary)}", Is.EqualTo($"{after} {flags}"), $"{name} on the ordinary processor, status {status}");
                });
            }
        }

        /// <summary>
        /// Instructions that leave the data status bits as they are. Privileged instructions are allowed.
        /// </summary>
        /// <param name="name">
        /// The name of the instruction, for the report.
        /// </param>
        /// <param name="code">
        /// The bytes of the instruction.
        /// </param>
        /// <param name="k">
        /// K afterwards, or -1 when it stays as it was.
        /// </param>
        [TestCase("SOLO and TUTTI", "FE 00 FE 01", -1)]
        [TestCase("PCC", "FF 14", -1)]
        [TestCase("DCC", "FF 15", -1)]
        [TestCase("DMON", "FF 16", -1)]
        [TestCase("CPGU", "FF 1A", -1)]
        [TestCase("CWIP", "FF 1B", -1)]
        [TestCase("PCTSB", "FF 1C", -1)]
        [TestCase("DCTSB", "FF 1D", -1)]
        [TestCase("NOOP", "03", -1)]
        [TestCase("SETK", "FE 02", 1)]
        [TestCase("CLRK", "FE 03", 0)]
        public void Flag(string name, string code, int k)
        {
            byte[] bytes = Convert.FromHexString(code.Replace(" ", ""));
            int instructions = name.Contains(" and ", StringComparison.Ordinal) ? 2 : 1;
            for (int status = 0; status < 2; status++)
            {
                string expected = ((k < 0 ? status : k) != 0 ? "K" : "") + (status != 0 ? "ZCSO" : "");
                OracleState seed = Seed(status, status);
                Assert.That(Flags(OracleRunner.RunMicroOnly(bytes, seed, null, null, out _, instructions, privileged: true, budgetOverride: 200000)), Is.EqualTo(expected), $"{name} on the microcode");
                Assert.That(Flags(OracleRunner.RunFunctionalOnly(bytes, seed, null, null, out _, instructions, privileged: true)), Is.EqualTo(expected), $"{name} on the ordinary processor");
            }
        }

        private static OracleState Seed(int status, int k)
        {
            OracleState seed = new OracleState { B = Base, R = Record };
            seed.K = k;
            seed.Zro = status;
            seed.Cry = status;
            seed.Sgn = status;
            seed.Ovfl = status;
            return seed;
        }

        private static string Text(OracleState end, char kind) => $"{(kind == 'I' ? end.X[0] : kind == 'F' ? end.A[0] : end.E[0]):X8} {end.R:X} {end.B:X} {Flags(end)}";

        private static string Flags(OracleState end)
            => (end.K != 0 ? "K" : "") + (end.Zro != 0 ? "Z" : "") + (end.Cry != 0 ? "C" : "") + (end.Sgn != 0 ? "S" : "") + (end.Ovfl != 0 ? "O" : "");

        private static string Bytes(uint[] values)
        {
            byte[] bytes = new byte[values.Length];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = (byte)values[i];
            }

            return Convert.ToHexString(bytes);
        }
    }
}
