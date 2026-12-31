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
    /// Operands an instruction can not use, and results that do not fit, against ND-05.009.4: a bit number outside the operand (chapter 9), zero to a negative power (12.3 and 12.4), and a
    /// product that is too small (11). Conversion to a bit in memory is here too.
    /// </summary>
    /// <remarks>
    /// Where the manual only names the trap, the rest follows from the microprogram: a bit number outside gives 0 in the register (001463B) and leaves the operand alone (001470B, 001477B, 001505B).
    /// A product that is too small counts as zero in the sum (002133B). A float zero turned into a bit in memory gives Z only when all eight bits of the byte are 0 afterwards: the word that writes
    /// the byte is also the one that saves the status (002725B). The other types save the status of the bit.
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.Children)]
    public sealed class OperandValueManualTests
    {
        private const uint LocalBase = 0x2000;
        private const uint Cell = LocalBase + 8;
        private const uint Half = LocalBase + 12;

        // The status bits that are looked at: Z, C, S, O, IOV, FU, FO and K.
        private const string Names = "ZCSOIUVK";
        private static readonly int[] Bits = [5, 6, 7, 9, 16, 13, 14, 8];

        private static readonly object[][] s_cases =
        [
            ["BY GETBI", "FC B4 D1 08", new uint[] { 0x11223345, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["BY PUTBI", "FD D4 D1 08", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["BY PUTBI", "FD D4 D1 08", new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["BY SETBI", "FE 80 D1 08", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["BY CLEBI", "FE 7D D1 08", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["BY GETBI", "FC B4 C1 08 08", new uint[] { 0x11223345, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["BY PUTBI", "FD D4 C1 08 08", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["BY PUTBI", "FD D4 C1 08 08", new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["BY SETBI", "FE 80 C1 08 08", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["BY CLEBI", "FE 7D C1 08 08", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["BY GETBI", "FC B4 D1 3F", new uint[] { 0x11223345, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["BY PUTBI", "FD D4 D1 3F", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["BY PUTBI", "FD D4 D1 3F", new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["BY SETBI", "FE 80 D1 3F", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["BY CLEBI", "FE 7D D1 3F", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["BY GETBI", "FC B4 C1 08 3F", new uint[] { 0x11223345, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["BY PUTBI", "FD D4 C1 08 3F", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["BY PUTBI", "FD D4 C1 08 3F", new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["BY SETBI", "FE 80 C1 08 3F", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["BY CLEBI", "FE 7D C1 08 3F", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["BY GETBI", "FC B4 D1 CD 80", new uint[] { 0x11223345, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["BY PUTBI", "FD D4 D1 CD 80", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["BY PUTBI", "FD D4 D1 CD 80", new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["BY SETBI", "FE 80 D1 CD 80", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["BY CLEBI", "FE 7D D1 CD 80", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["BY GETBI", "FC B4 C1 08 CD 80", new uint[] { 0x11223345, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["BY PUTBI", "FD D4 C1 08 CD 80", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["BY PUTBI", "FD D4 C1 08 CD 80", new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["BY SETBI", "FE 80 C1 08 CD 80", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["BY CLEBI", "FE 7D C1 08 CD 80", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["H GETBI", "FC B8 D1 10", new uint[] { 0x11223345, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["H PUTBI", "FD D8 D1 10", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["H PUTBI", "FD D8 D1 10", new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["H SETBI", "FE 81 D1 10", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["H CLEBI", "FE 7E D1 10", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["H GETBI", "FC B8 C1 08 10", new uint[] { 0x11223345, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["H PUTBI", "FD D8 C1 08 10", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["H PUTBI", "FD D8 C1 08 10", new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["H SETBI", "FE 81 C1 08 10", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["H CLEBI", "FE 7E C1 08 10", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["H GETBI", "FC B8 D1 3F", new uint[] { 0x11223345, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["H PUTBI", "FD D8 D1 3F", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["H PUTBI", "FD D8 D1 3F", new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["H SETBI", "FE 81 D1 3F", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["H CLEBI", "FE 7E D1 3F", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["H GETBI", "FC B8 C1 08 3F", new uint[] { 0x11223345, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["H PUTBI", "FD D8 C1 08 3F", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["H PUTBI", "FD D8 C1 08 3F", new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["H SETBI", "FE 81 C1 08 3F", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["H CLEBI", "FE 7E C1 08 3F", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["H GETBI", "FC B8 D1 CD 80", new uint[] { 0x11223345, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["H PUTBI", "FD D8 D1 CD 80", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["H PUTBI", "FD D8 D1 CD 80", new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["H SETBI", "FE 81 D1 CD 80", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["H CLEBI", "FE 7E D1 CD 80", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["H GETBI", "FC B8 C1 08 CD 80", new uint[] { 0x11223345, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["H PUTBI", "FD D8 C1 08 CD 80", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["H PUTBI", "FD D8 C1 08 CD 80", new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["H SETBI", "FE 81 C1 08 CD 80", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["H CLEBI", "FE 7E C1 08 CD 80", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["W GETBI", "FD D0 D1 CD 20", new uint[] { 0x11223345, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["W PUTBI", "FD DC D1 CD 20", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["W PUTBI", "FD DC D1 CD 20", new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["W SETBI", "FE 82 D1 CD 20", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["W CLEBI", "FE 7F D1 CD 20", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["W GETBI", "FD D0 C1 08 CD 20", new uint[] { 0x11223345, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["W PUTBI", "FD DC C1 08 CD 20", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["W PUTBI", "FD DC C1 08 CD 20", new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["W SETBI", "FE 82 C1 08 CD 20", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["W CLEBI", "FE 7F C1 08 CD 20", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["W GETBI", "FD D0 D1 3F", new uint[] { 0x11223345, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["W PUTBI", "FD DC D1 3F", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["W PUTBI", "FD DC D1 3F", new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["W SETBI", "FE 82 D1 3F", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["W CLEBI", "FE 7F D1 3F", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["W GETBI", "FD D0 C1 08 3F", new uint[] { 0x11223345, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["W PUTBI", "FD DC C1 08 3F", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["W PUTBI", "FD DC C1 08 3F", new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["W SETBI", "FE 82 C1 08 3F", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["W CLEBI", "FE 7F C1 08 3F", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["W GETBI", "FD D0 D1 CD 80", new uint[] { 0x11223345, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["W PUTBI", "FD DC D1 CD 80", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["W PUTBI", "FD DC D1 CD 80", new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["W SETBI", "FE 82 D1 CD 80", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["W CLEBI", "FE 7F D1 CD 80", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["W GETBI", "FD D0 C1 08 CD 80", new uint[] { 0x11223345, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["W PUTBI", "FD DC C1 08 CD 80", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["W PUTBI", "FD DC C1 08 CD 80", new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["W SETBI", "FE 82 C1 08 CD 80", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "I"],
            ["W CLEBI", "FE 7F C1 08 CD 80", new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223345, 0x0, 0x55667788, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["BY IXI, 0 to the -3", "FC C8 D1 3D", new uint[] { 0x11223344, 0x0, 0xAABBCC00, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xAABBCC00, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["BY IXI, 0 to the -2", "FC C8 D1 3E", new uint[] { 0x11223344, 0x0, 0xAABBCC00, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xAABBCC00, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["BY IXI, 1 to the -3", "FC C8 D1 3D", new uint[] { 0x11223344, 0x0, 0xAABBCC01, 0x0, 0xA1B2C3D4 }, new uint[] { 0x1, 0x0, 0xAABBCC01, 0x0, 0xA1B2C3D4 }, ""],
            ["BY IXI, 1 to the -2", "FC C8 D1 3E", new uint[] { 0x11223344, 0x0, 0xAABBCC01, 0x0, 0xA1B2C3D4 }, new uint[] { 0x1, 0x0, 0xAABBCC01, 0x0, 0xA1B2C3D4 }, ""],
            ["BY IXI, -1 to the -3", "FC C8 D1 3D", new uint[] { 0x11223344, 0x0, 0xAABBCCFF, 0x0, 0xA1B2C3D4 }, new uint[] { 0xFF, 0x0, 0xAABBCCFF, 0x0, 0xA1B2C3D4 }, "S"],
            ["BY IXI, -1 to the -2", "FC C8 D1 3E", new uint[] { 0x11223344, 0x0, 0xAABBCCFF, 0x0, 0xA1B2C3D4 }, new uint[] { 0x1, 0x0, 0xAABBCCFF, 0x0, 0xA1B2C3D4 }, ""],
            ["BY IXI, 2 to the -1", "FC C8 D1 3F", new uint[] { 0x11223344, 0x0, 0xAABBCC02, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xAABBCC02, 0x0, 0xA1B2C3D4 }, "Z"],
            ["BY IXI, -2 to the -3", "FC C8 D1 3D", new uint[] { 0x11223344, 0x0, 0xAABBCCFE, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xAABBCCFE, 0x0, 0xA1B2C3D4 }, "Z"],
            ["BY IXI, 5 to the -2", "FC C8 D1 3E", new uint[] { 0x11223344, 0x0, 0xAABBCC05, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xAABBCC05, 0x0, 0xA1B2C3D4 }, "Z"],
            ["H IXI, 0 to the -3", "FC CC D1 3D", new uint[] { 0x11223344, 0x0, 0xAABB0000, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xAABB0000, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["H IXI, 0 to the -2", "FC CC D1 3E", new uint[] { 0x11223344, 0x0, 0xAABB0000, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xAABB0000, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["H IXI, 1 to the -3", "FC CC D1 3D", new uint[] { 0x11223344, 0x0, 0xAABB0001, 0x0, 0xA1B2C3D4 }, new uint[] { 0x1, 0x0, 0xAABB0001, 0x0, 0xA1B2C3D4 }, ""],
            ["H IXI, 1 to the -2", "FC CC D1 3E", new uint[] { 0x11223344, 0x0, 0xAABB0001, 0x0, 0xA1B2C3D4 }, new uint[] { 0x1, 0x0, 0xAABB0001, 0x0, 0xA1B2C3D4 }, ""],
            ["H IXI, -1 to the -3", "FC CC D1 3D", new uint[] { 0x11223344, 0x0, 0xAABBFFFF, 0x0, 0xA1B2C3D4 }, new uint[] { 0xFFFF, 0x0, 0xAABBFFFF, 0x0, 0xA1B2C3D4 }, "S"],
            ["H IXI, -1 to the -2", "FC CC D1 3E", new uint[] { 0x11223344, 0x0, 0xAABBFFFF, 0x0, 0xA1B2C3D4 }, new uint[] { 0x1, 0x0, 0xAABBFFFF, 0x0, 0xA1B2C3D4 }, ""],
            ["H IXI, 2 to the -1", "FC CC D1 3F", new uint[] { 0x11223344, 0x0, 0xAABB0002, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xAABB0002, 0x0, 0xA1B2C3D4 }, "Z"],
            ["H IXI, -2 to the -3", "FC CC D1 3D", new uint[] { 0x11223344, 0x0, 0xAABBFFFE, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xAABBFFFE, 0x0, 0xA1B2C3D4 }, "Z"],
            ["H IXI, 5 to the -2", "FC CC D1 3E", new uint[] { 0x11223344, 0x0, 0xAABB0005, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xAABB0005, 0x0, 0xA1B2C3D4 }, "Z"],
            ["W IXI, 0 to the -3", "FC D0 D1 3D", new uint[] { 0x11223344, 0x0, 0x0, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0x0, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["W IXI, 0 to the -2", "FC D0 D1 3E", new uint[] { 0x11223344, 0x0, 0x0, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0x0, 0x0, 0xA1B2C3D4 }, "ZI"],
            ["W IXI, 1 to the -3", "FC D0 D1 3D", new uint[] { 0x11223344, 0x0, 0x1, 0x0, 0xA1B2C3D4 }, new uint[] { 0x1, 0x0, 0x1, 0x0, 0xA1B2C3D4 }, ""],
            ["W IXI, 1 to the -2", "FC D0 D1 3E", new uint[] { 0x11223344, 0x0, 0x1, 0x0, 0xA1B2C3D4 }, new uint[] { 0x1, 0x0, 0x1, 0x0, 0xA1B2C3D4 }, ""],
            ["W IXI, -1 to the -3", "FC D0 D1 3D", new uint[] { 0x11223344, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, new uint[] { 0xFFFFFFFF, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, "S"],
            ["W IXI, -1 to the -2", "FC D0 D1 3E", new uint[] { 0x11223344, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, new uint[] { 0x1, 0x0, 0xFFFFFFFF, 0x0, 0xA1B2C3D4 }, ""],
            ["W IXI, 2 to the -1", "FC D0 D1 3F", new uint[] { 0x11223344, 0x0, 0x2, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0x2, 0x0, 0xA1B2C3D4 }, "Z"],
            ["W IXI, -2 to the -3", "FC D0 D1 3D", new uint[] { 0x11223344, 0x0, 0xFFFFFFFE, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0xFFFFFFFE, 0x0, 0xA1B2C3D4 }, "Z"],
            ["W IXI, 5 to the -2", "FC D0 D1 3E", new uint[] { 0x11223344, 0x0, 0x5, 0x0, 0xA1B2C3D4 }, new uint[] { 0x0, 0x0, 0x5, 0x0, 0xA1B2C3D4 }, "Z"],
            ["F AXI, 0 to the -1", "FC C0 D1 3F", new uint[] { 0x11223344, 0x55667788, 0x0, 0x0, 0xA1B2C3D4 }, new uint[] { 0x7FFFFFFF, 0x55667788, 0x0, 0x0, 0xA1B2C3D4 }, "I"],
            ["F AXI, 0 to the -2", "FC C0 D1 3E", new uint[] { 0x11223344, 0x55667788, 0x0, 0x0, 0xA1B2C3D4 }, new uint[] { 0x7FFFFFFF, 0x55667788, 0x0, 0x0, 0xA1B2C3D4 }, "I"],
            ["D AXI, 0 to the -1", "FC C4 D1 3F", new uint[] { 0x11223344, 0x55667788, 0x0, 0x0, 0xA1B2C3D4 }, new uint[] { 0x7FFFFFFF, 0xFFFFFFFF, 0x0, 0x0, 0xA1B2C3D4 }, "I"],
            ["F AXI, 0 to the 0", "FC C0 D1 00", new uint[] { 0x11223344, 0x55667788, 0x0, 0x0, 0xA1B2C3D4 }, new uint[] { 0x40400000, 0x55667788, 0x0, 0x0, 0xA1B2C3D4 }, ""],
            ["F MULAD, the product underflows", "FC F0 C4 00 00 20 0C D1", new uint[] { 0x400000, 0x0, 0x40400000, 0x0, 0x10000000 }, new uint[] { 0x40400000, 0x0, 0x40400000, 0x0, 0x10000000 }, "U"],
            ["F MULAD, the product underflows below zero", "FC F0 C4 00 00 20 0C D1", new uint[] { 0x80400000, 0x0, 0xC0400000, 0x0, 0x10000000 }, new uint[] { 0xC0400000, 0x0, 0xC0400000, 0x0, 0x10000000 }, "SU"],
            ["F PSUM, the product underflows", "FD 04 D1 C4 00 00 20 0C", new uint[] { 0x40400000, 0x0, 0x400000, 0x0, 0x10000000 }, new uint[] { 0x40400000, 0x0, 0x400000, 0x0, 0x10000000 }, "U"],
            ["D MULAD, the product underflows", "FC F4 C4 00 00 20 0C D1", new uint[] { 0x400000, 0x0, 0x40400000, 0x0, 0x10000000 }, new uint[] { 0x40400000, 0x0, 0x40400000, 0x0, 0x10000000 }, "U"],
            ["D MULAD, the product underflows below zero", "FC F4 C4 00 00 20 0C D1", new uint[] { 0x80400000, 0x0, 0xC0400000, 0x0, 0x10000000 }, new uint[] { 0xC0400000, 0x0, 0xC0400000, 0x0, 0x10000000 }, "SU"],
            ["D PSUM, the product underflows", "FD 08 D1 C4 00 00 20 0C", new uint[] { 0x40400000, 0x0, 0x400000, 0x0, 0x10000000 }, new uint[] { 0x40400000, 0x0, 0x400000, 0x0, 0x10000000 }, "U"],
            ["BY BICONV to memory", "FD 49 D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0xAABBCC80, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0xAABBCC80, 0x0, 0xA1B2C3D4 }, ""],
            ["BY BICONV to memory", "FD 49 D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0xAABBCC80, 0x0, 0xA0B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0xAABBCC80, 0x0, 0xA1B2C3D4 }, ""],
            ["BY BICONV to memory", "FD 49 D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0xAABBCC01, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0xAABBCC01, 0x0, 0xA1B2C3D4 }, ""],
            ["BY BICONV to memory", "FD 49 D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0xAABBCC01, 0x0, 0xA0B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0xAABBCC01, 0x0, 0xA1B2C3D4 }, ""],
            ["BY BICONV to memory", "FD 49 D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0xAABBCC00, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0xAABBCC00, 0x0, 0xA0B2C3D4 }, "Z"],
            ["BY BICONV to memory", "FD 49 D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0xAABBCC00, 0x0, 0xA0B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0xAABBCC00, 0x0, 0xA0B2C3D4 }, "Z"],
            ["H BICONV to memory", "FD 4E D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0xAABB8000, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0xAABB8000, 0x0, 0xA1B2C3D4 }, ""],
            ["H BICONV to memory", "FD 4E D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0xAABB8000, 0x0, 0xA0B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0xAABB8000, 0x0, 0xA1B2C3D4 }, ""],
            ["H BICONV to memory", "FD 4E D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0xAABB0001, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0xAABB0001, 0x0, 0xA1B2C3D4 }, ""],
            ["H BICONV to memory", "FD 4E D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0xAABB0001, 0x0, 0xA0B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0xAABB0001, 0x0, 0xA1B2C3D4 }, ""],
            ["H BICONV to memory", "FD 4E D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0xAABB0000, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0xAABB0000, 0x0, 0xA0B2C3D4 }, "Z"],
            ["H BICONV to memory", "FD 4E D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0xAABB0000, 0x0, 0xA0B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0xAABB0000, 0x0, 0xA0B2C3D4 }, "Z"],
            ["W BICONV to memory", "FD 53 D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0x80000000, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0x80000000, 0x0, 0xA1B2C3D4 }, ""],
            ["W BICONV to memory", "FD 53 D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0x80000000, 0x0, 0xA0B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0x80000000, 0x0, 0xA1B2C3D4 }, ""],
            ["W BICONV to memory", "FD 53 D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0x1, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0x1, 0x0, 0xA1B2C3D4 }, ""],
            ["W BICONV to memory", "FD 53 D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0x1, 0x0, 0xA0B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0x1, 0x0, 0xA1B2C3D4 }, ""],
            ["W BICONV to memory", "FD 53 D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0x0, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0x0, 0x0, 0xA0B2C3D4 }, "Z"],
            ["W BICONV to memory", "FD 53 D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0x0, 0x0, 0xA0B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0x0, 0x0, 0xA0B2C3D4 }, "Z"],
            ["F BICONV to memory", "FD 58 D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0xC0400000, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0xC0400000, 0x0, 0xA1B2C3D4 }, ""],
            ["F BICONV to memory", "FD 58 D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0xC0400000, 0x0, 0xA0B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0xC0400000, 0x0, 0xA1B2C3D4 }, ""],
            ["F BICONV to memory", "FD 58 D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0x40400000, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0x40400000, 0x0, 0xA1B2C3D4 }, ""],
            ["F BICONV to memory", "FD 58 D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0x40400000, 0x0, 0xA0B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0x40400000, 0x0, 0xA1B2C3D4 }, ""],
            ["F BICONV to memory", "FD 58 D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0x0, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0x0, 0x0, 0xA0B2C3D4 }, ""],
            ["F BICONV to memory", "FD 58 D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0x0, 0x0, 0xA0B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0x0, 0x0, 0xA0B2C3D4 }, ""],
            ["F BICONV to memory", "FD 58 D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0x0, 0x0, 0x1B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0x0, 0x0, 0xB2C3D4 }, "Z"],
            ["D BICONV to memory", "FD 5D D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0xC0400000, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0xC0400000, 0x0, 0xA1B2C3D4 }, ""],
            ["D BICONV to memory", "FD 5D D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0xC0400000, 0x0, 0xA0B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0xC0400000, 0x0, 0xA1B2C3D4 }, ""],
            ["D BICONV to memory", "FD 5D D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0x40400000, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0x40400000, 0x0, 0xA1B2C3D4 }, ""],
            ["D BICONV to memory", "FD 5D D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0x40400000, 0x0, 0xA0B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0x40400000, 0x0, 0xA1B2C3D4 }, ""],
            ["D BICONV to memory", "FD 5D D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0x0, 0x0, 0xA1B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0x0, 0x0, 0xA0B2C3D4 }, "Z"],
            ["D BICONV to memory", "FD 5D D1 C1 08", new uint[] { 0x11223344, 0x55667788, 0x0, 0x0, 0xA0B2C3D4 }, new uint[] { 0x11223344, 0x55667788, 0x0, 0x0, 0xA0B2C3D4 }, "Z"],
            ["F MULAD, the product overflows", "FC F0 D1 D1", new uint[] { 0x7FFFFFFF, 0x55667788, 0x40800000, 0x0, 0x5 }, new uint[] { 0x7FFFFFFF, 0x55667788, 0x40800000, 0x0, 0x5 }, "V"],
            ["F MULAD, the product overflows below zero", "FC F0 D1 D1", new uint[] { 0xFFFFFFFF, 0x55667788, 0x40800000, 0x0, 0x5 }, new uint[] { 0xFFFFFFFF, 0x55667788, 0x40800000, 0x0, 0x5 }, "SV"],
            ["F MULAD, the largest number less itself", "FC F0 D1 C1 08", new uint[] { 0x7FFFFFFF, 0x55667788, 0x40800000, 0x0, 0xFFFFFFFF }, new uint[] { 0x0, 0x55667788, 0x40800000, 0x0, 0xFFFFFFFF }, "ZV"],
            ["F PSUM, the product overflows", "FD 04 D1 D1", new uint[] { 0x40400000, 0x55667788, 0x7FFFFFFF, 0x0, 0x5 }, new uint[] { 0x7FFFFFFF, 0x55667788, 0x7FFFFFFF, 0x0, 0x5 }, "V"],
            ["F PSUM, the largest number less itself", "FD 04 D1 D1", new uint[] { 0xFFFFFFFF, 0x55667788, 0x7FFFFFFF, 0x0, 0x5 }, new uint[] { 0x0, 0x55667788, 0x7FFFFFFF, 0x0, 0x5 }, "ZV"],
            ["D MULAD, the product overflows", "FC F4 D1 D1", new uint[] { 0x7FFFFFFF, 0xFFFFFFFF, 0x40800000, 0x0, 0x5 }, new uint[] { 0x7FFFFFFF, 0xFFFFFFFF, 0x40800000, 0x0, 0x5 }, "V"],
            ["D MULAD, the product overflows below zero", "FC F4 D1 D1", new uint[] { 0xFFFFFFFF, 0xFFFFFFFF, 0x40800000, 0x0, 0x5 }, new uint[] { 0xFFFFFFFF, 0xFFFFFFFF, 0x40800000, 0x0, 0x5 }, "SV"],
            ["D MULAD, the largest number less itself", "FC F4 D1 C1 08", new uint[] { 0x7FFFFFFF, 0xFFFFFFFF, 0x40800000, 0x0, 0xFFFFFFFF }, new uint[] { 0x0, 0x0, 0x40800000, 0x0, 0xFFFFFFFF }, "ZV"],
            ["D PSUM, the product overflows", "FD 08 D1 D1", new uint[] { 0x40400000, 0x0, 0x7FFFFFFF, 0x0, 0x5 }, new uint[] { 0x7FFFFFFF, 0xFFFFFFFF, 0x7FFFFFFF, 0x0, 0x5 }, "V"],
            ["D PSUM, the largest number less itself", "FD 08 D1 D1", new uint[] { 0xFFFFFFFF, 0xFFFFFFFF, 0x7FFFFFFF, 0x0, 0x5 }, new uint[] { 0x0, 0x0, 0x7FFFFFFF, 0x0, 0x5 }, "ZV"],
            ["BY SHL by 8", "FC A8 D0 08", new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["BY SHL by 8", "FC A8 D0 08", new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, "ZI"],
            ["BY SHL by 8", "FC A8 D0 08", new uint[] { 0x7F, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x7F, 0x0, 0x11223344, 0x0, 0x5 }, "I"],
            ["BY SHL by -8", "FC A8 D0 38", new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["BY SHL by -8", "FC A8 D0 38", new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, "ZI"],
            ["BY SHL by -8", "FC A8 D0 38", new uint[] { 0x7F, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x7F, 0x0, 0x11223344, 0x0, 0x5 }, "I"],
            ["BY SHL by 9", "FC A8 D0 09", new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["BY SHL by 127", "FC A8 D0 CD 7F", new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["BY SHL by -128", "FC A8 D0 CD 80", new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["BY SHA by 8", "FC AB D0 08", new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["BY SHA by 8", "FC AB D0 08", new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, "ZI"],
            ["BY SHA by 8", "FC AB D0 08", new uint[] { 0x7F, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x7F, 0x0, 0x11223344, 0x0, 0x5 }, "I"],
            ["BY SHA by -8", "FC AB D0 38", new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["BY SHA by -8", "FC AB D0 38", new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, "ZI"],
            ["BY SHA by -8", "FC AB D0 38", new uint[] { 0x7F, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x7F, 0x0, 0x11223344, 0x0, 0x5 }, "I"],
            ["BY SHA by 9", "FC AB D0 09", new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["BY SHA by 127", "FC AB D0 CD 7F", new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["BY SHA by -128", "FC AB D0 CD 80", new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["BY SHR by 8", "FC AE D0 08", new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["BY SHR by 8", "FC AE D0 08", new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, "ZI"],
            ["BY SHR by 8", "FC AE D0 08", new uint[] { 0x7F, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x7F, 0x0, 0x11223344, 0x0, 0x5 }, "I"],
            ["BY SHR by -8", "FC AE D0 38", new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["BY SHR by -8", "FC AE D0 38", new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, "ZI"],
            ["BY SHR by -8", "FC AE D0 38", new uint[] { 0x7F, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x7F, 0x0, 0x11223344, 0x0, 0x5 }, "I"],
            ["BY SHR by 9", "FC AE D0 09", new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["BY SHR by 127", "FC AE D0 CD 7F", new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["BY SHR by -128", "FC AE D0 CD 80", new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["H SHL by 16", "FC A9 D0 10", new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["H SHL by 16", "FC A9 D0 10", new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, "ZI"],
            ["H SHL by 16", "FC A9 D0 10", new uint[] { 0x7FFF, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x7FFF, 0x0, 0x11223344, 0x0, 0x5 }, "I"],
            ["H SHL by -16", "FC A9 D0 30", new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["H SHL by -16", "FC A9 D0 30", new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, "ZI"],
            ["H SHL by -16", "FC A9 D0 30", new uint[] { 0x7FFF, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x7FFF, 0x0, 0x11223344, 0x0, 0x5 }, "I"],
            ["H SHL by 17", "FC A9 D0 11", new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["H SHL by 127", "FC A9 D0 CD 7F", new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["H SHL by -128", "FC A9 D0 CD 80", new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["H SHA by 16", "FC AC D0 10", new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["H SHA by 16", "FC AC D0 10", new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, "ZI"],
            ["H SHA by 16", "FC AC D0 10", new uint[] { 0x7FFF, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x7FFF, 0x0, 0x11223344, 0x0, 0x5 }, "I"],
            ["H SHA by -16", "FC AC D0 30", new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["H SHA by -16", "FC AC D0 30", new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, "ZI"],
            ["H SHA by -16", "FC AC D0 30", new uint[] { 0x7FFF, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x7FFF, 0x0, 0x11223344, 0x0, 0x5 }, "I"],
            ["H SHA by 17", "FC AC D0 11", new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["H SHA by 127", "FC AC D0 CD 7F", new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["H SHA by -128", "FC AC D0 CD 80", new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["H SHR by 16", "FC AF D0 10", new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["H SHR by 16", "FC AF D0 10", new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, "ZI"],
            ["H SHR by 16", "FC AF D0 10", new uint[] { 0x7FFF, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x7FFF, 0x0, 0x11223344, 0x0, 0x5 }, "I"],
            ["H SHR by -16", "FC AF D0 30", new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["H SHR by -16", "FC AF D0 30", new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, "ZI"],
            ["H SHR by -16", "FC AF D0 30", new uint[] { 0x7FFF, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x7FFF, 0x0, 0x11223344, 0x0, 0x5 }, "I"],
            ["H SHR by 17", "FC AF D0 11", new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["H SHR by 127", "FC AF D0 CD 7F", new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["H SHR by -128", "FC AF D0 CD 80", new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x8000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["W SHL by 32", "FC AA D0 CD 20", new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["W SHL by 32", "FC AA D0 CD 20", new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, "ZI"],
            ["W SHL by 32", "FC AA D0 CD 20", new uint[] { 0x7FFFFFFF, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x7FFFFFFF, 0x0, 0x11223344, 0x0, 0x5 }, "I"],
            ["W SHL by -32", "FC AA D0 20", new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["W SHL by -32", "FC AA D0 20", new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, "ZI"],
            ["W SHL by -32", "FC AA D0 20", new uint[] { 0x7FFFFFFF, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x7FFFFFFF, 0x0, 0x11223344, 0x0, 0x5 }, "I"],
            ["W SHL by 33", "FC AA D0 CD 21", new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["W SHL by 127", "FC AA D0 CD 7F", new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["W SHL by -128", "FC AA D0 CD 80", new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["W SHA by 32", "FC AD D0 CD 20", new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["W SHA by 32", "FC AD D0 CD 20", new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, "ZI"],
            ["W SHA by 32", "FC AD D0 CD 20", new uint[] { 0x7FFFFFFF, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x7FFFFFFF, 0x0, 0x11223344, 0x0, 0x5 }, "I"],
            ["W SHA by -32", "FC AD D0 20", new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["W SHA by -32", "FC AD D0 20", new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, "ZI"],
            ["W SHA by -32", "FC AD D0 20", new uint[] { 0x7FFFFFFF, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x7FFFFFFF, 0x0, 0x11223344, 0x0, 0x5 }, "I"],
            ["W SHA by 33", "FC AD D0 CD 21", new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["W SHA by 127", "FC AD D0 CD 7F", new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["W SHA by -128", "FC AD D0 CD 80", new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["W SHR by 32", "FC B0 D0 CD 20", new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["W SHR by 32", "FC B0 D0 CD 20", new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, "ZI"],
            ["W SHR by 32", "FC B0 D0 CD 20", new uint[] { 0x7FFFFFFF, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x7FFFFFFF, 0x0, 0x11223344, 0x0, 0x5 }, "I"],
            ["W SHR by -32", "FC B0 D0 20", new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["W SHR by -32", "FC B0 D0 20", new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x0, 0x0, 0x11223344, 0x0, 0x5 }, "ZI"],
            ["W SHR by -32", "FC B0 D0 20", new uint[] { 0x7FFFFFFF, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x7FFFFFFF, 0x0, 0x11223344, 0x0, 0x5 }, "I"],
            ["W SHR by 33", "FC B0 D0 CD 21", new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["W SHR by 127", "FC B0 D0 CD 7F", new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["W SHR by -128", "FC B0 D0 CD 80", new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, new uint[] { 0x80000000, 0x0, 0x11223344, 0x0, 0x5 }, "SI"],
            ["W CHAIN from 0, no levels", "FD 6C C4 00 00 00 00 04 00", new uint[] { 0x5, 0x0, 0x5, 0x0, 0x5 }, new uint[] { 0x0, 0x0, 0x5, 0x0, 0x5 }, "ZK"],
            ["W CHAIN from 0, a negative number of levels", "FD 6C C4 00 00 00 00 04 3F", new uint[] { 0x5, 0x0, 0x5, 0x0, 0x5 }, new uint[] { 0x0, 0x0, 0x5, 0x0, 0x5 }, "ZIK"],
            ["W CHAIN, a negative number of levels", "FD 6C C4 00 00 60 00 04 3F", new uint[] { 0x5, 0x0, 0x5, 0x0, 0x5 }, new uint[] { 0x6000, 0x0, 0x5, 0x0, 0x5 }, "I"],
            ["W CHAIN, no levels", "FD 6C C4 00 00 60 00 04 00", new uint[] { 0x5, 0x0, 0x5, 0x0, 0x5 }, new uint[] { 0x6000, 0x0, 0x5, 0x0, 0x5 }, ""],
        ];

        /// <summary>
        /// One instruction on the microcode, with Z, C, S and O all 0 and all 1 before it.
        /// </summary>
        /// <param name="name">
        /// The name of the instruction, for the report.
        /// </param>
        /// <param name="code">
        /// The bytes of the instruction. C1 08 is the word at B.8; the word after it holds a float number of the size of the smallest one, 1/8 or less.
        /// </param>
        /// <param name="before">
        /// R1 and its lower half, R2 and its lower half, and the word in memory before the instruction.
        /// </param>
        /// <param name="after">
        /// The same five afterwards.
        /// </param>
        /// <param name="flags">
        /// The status bits that are set afterwards: Z, C, S, O, and I for an illegal operand value, U for floating underflow, V for floating overflow, K.
        /// </param>
        [TestCaseSource(nameof(s_cases))]
        public void ResultAndTraps(string name, string code, uint[] before, uint[] after, string flags)
        {
            for (int status = 0; status < 2; status++)
            {
                ulong end = 0;
                OracleState state = OracleRunner.RunMicroOnly(Bytes(code), Seed(before, status), Memory(before), Memory(before), out uint[] memory, microInspect: cpu => end = cpu.Regs.S1);
                Assert.That(Text(name, state, memory, end), Is.EqualTo(Expected(after, flags)), $"{name}, status {status}");
            }
        }

        /// <summary>
        /// The same on the ordinary processor.
        /// </summary>
        /// <param name="name">
        /// The name of the instruction, for the report.
        /// </param>
        /// <param name="code">
        /// The bytes of the instruction.
        /// </param>
        /// <param name="before">
        /// R1 and its lower half, R2 and its lower half, and the word in memory before the instruction.
        /// </param>
        /// <param name="after">
        /// The same five afterwards.
        /// </param>
        /// <param name="flags">
        /// The status bits that are set afterwards.
        /// </param>
        [TestCaseSource(nameof(s_cases))]
        public void ResultAndTraps_OrdinaryProcessor(string name, string code, uint[] before, uint[] after, string flags)
        {
            for (int status = 0; status < 2; status++)
            {
                RetroCore.CPU.ND500.CpuND500? processor = null;
                OracleState state = OracleRunner.RunFunctionalOnly(Bytes(code), Seed(before, status), Memory(before), Memory(before), out uint[] memory, functionalSetup: cpu => processor = cpu);
                Assert.That(Text(name, state, memory, processor!.regs.ST.ReadBits()), Is.EqualTo(Expected(after, flags)), $"{name}, status {status}");
            }
        }

        /// <summary>
        /// A jump on a status bit (13.3). Bits 0 to 29 can be tested. With another number the jump is never done for ST and always for -ST, with the illegal operand trap (002237B, 002240B). The data status bits stay.
        /// </summary>
        /// <param name="code">
        /// The bytes of the instruction.
        /// </param>
        /// <param name="distance">
        /// How far P moves.
        /// </param>
        /// <param name="outside">
        /// True for a bit number that does not exist.
        /// </param>
        [TestCase("FC 7B 1E 20", 4, true)]
        [TestCase("FD 64 1E 01 00", 5, true)]
        [TestCase("FD 65 1E 20", 32, true)]
        [TestCase("FC 84 1E 01 00", 256, true)]
        [TestCase("FC 7B 1F 20", 4, true)]
        [TestCase("FD 64 1F 01 00", 5, true)]
        [TestCase("FD 65 1F 20", 32, true)]
        [TestCase("FC 84 1F 01 00", 256, true)]
        [TestCase("FC 7B 3F 20", 4, true)]
        [TestCase("FD 64 3F 01 00", 5, true)]
        [TestCase("FD 65 3F 20", 32, true)]
        [TestCase("FC 84 3F 01 00", 256, true)]
        [TestCase("FC 7B CD 80 20", 5, true)]
        [TestCase("FD 64 CD 80 01 00", 6, true)]
        [TestCase("FD 65 CD 80 20", 32, true)]
        [TestCase("FC 84 CD 80 01 00", 256, true)]
        [TestCase("FC 7B CD 20 20", 5, true)]
        [TestCase("FD 64 CD 20 01 00", 6, true)]
        [TestCase("FD 65 CD 20 20", 32, true)]
        [TestCase("FC 84 CD 20 01 00", 256, true)]
        [TestCase("FC 7B 1D 20", 4, false)]
        [TestCase("FD 65 1D 20", 32, false)]
        [TestCase("FC 7B 05 20", 32, false)]
        [TestCase("FD 65 05 20", 4, false)]
        public void JumpOnStatusBit(string code, int distance, bool outside)
        {
            OracleState seed = Seed([1, 0, 1, 0, 0], 1);
            string expected = $"{distance} ZCSO{(outside ? "I" : "")}";
            ulong end = 0;
            OracleState state = OracleRunner.RunMicroOnly(Bytes(code), seed, null, null, out _, microInspect: cpu => end = cpu.Regs.S1);
            Assert.That($"{state.P - OracleRunner.Program} {StatusNames(end)}", Is.EqualTo(expected));
        }

        /// <summary>
        /// The same on the ordinary processor.
        /// </summary>
        /// <param name="code">
        /// The bytes of the instruction.
        /// </param>
        /// <param name="distance">
        /// How far P moves.
        /// </param>
        /// <param name="outside">
        /// True for a bit number that does not exist.
        /// </param>
        [TestCase("FC 7B 1E 20", 4, true)]
        [TestCase("FD 64 1E 01 00", 5, true)]
        [TestCase("FD 65 1E 20", 32, true)]
        [TestCase("FC 84 1E 01 00", 256, true)]
        [TestCase("FC 7B 1F 20", 4, true)]
        [TestCase("FD 64 1F 01 00", 5, true)]
        [TestCase("FD 65 1F 20", 32, true)]
        [TestCase("FC 84 1F 01 00", 256, true)]
        [TestCase("FC 7B 3F 20", 4, true)]
        [TestCase("FD 64 3F 01 00", 5, true)]
        [TestCase("FD 65 3F 20", 32, true)]
        [TestCase("FC 84 3F 01 00", 256, true)]
        [TestCase("FC 7B CD 80 20", 5, true)]
        [TestCase("FD 64 CD 80 01 00", 6, true)]
        [TestCase("FD 65 CD 80 20", 32, true)]
        [TestCase("FC 84 CD 80 01 00", 256, true)]
        [TestCase("FC 7B CD 20 20", 5, true)]
        [TestCase("FD 64 CD 20 01 00", 6, true)]
        [TestCase("FD 65 CD 20 20", 32, true)]
        [TestCase("FC 84 CD 20 01 00", 256, true)]
        [TestCase("FC 7B 1D 20", 4, false)]
        [TestCase("FD 65 1D 20", 32, false)]
        [TestCase("FC 7B 05 20", 32, false)]
        [TestCase("FD 65 05 20", 4, false)]
        public void JumpOnStatusBit_OrdinaryProcessor(string code, int distance, bool outside)
        {
            OracleState seed = Seed([1, 0, 1, 0, 0], 1);
            string expected = $"{distance} ZCSO{(outside ? "I" : "")}";
            RetroCore.CPU.ND500.CpuND500? processor = null;
            OracleState state = OracleRunner.RunFunctionalOnly(Bytes(code), seed, null, null, out _, functionalSetup: cpu => processor = cpu);
            Assert.That($"{state.P - OracleRunner.Program} {StatusNames(processor!.regs.ST.ReadBits())}", Is.EqualTo(expected));
        }

        private static byte[] Bytes(string code)
        {
            return Convert.FromHexString(code.Replace(" ", ""));
        }

        private static OracleRunner.MemCell[] Memory(uint[] before)
        {
            return [new OracleRunner.MemCell(Cell, 4, before[4]), new OracleRunner.MemCell(Half, 4, before[4]), new OracleRunner.MemCell(Half + 4, 4, 0)];
        }

        private static OracleState Seed(uint[] before, int status)
        {
            OracleState seed = new OracleState();
            seed.B = LocalBase;
            seed.X[0] = before[0];
            seed.X[1] = before[2];
            seed.A[0] = before[0];
            seed.E[0] = before[1];
            seed.A[1] = before[2];
            seed.E[1] = before[3];
            seed.Zro = status;
            seed.Cry = status;
            seed.Sgn = status;
            seed.Ovfl = status;
            return seed;
        }

        private static string Expected(uint[] after, string flags)
        {
            return $"{after[0]:X8} {after[1]:X8} {after[2]:X8} {after[3]:X8} {after[4]:X8} {flags}";
        }

        private static string Text(string name, OracleState end, uint[] memory, ulong status)
        {
            bool real = name[0] is 'F' or 'D';
            string set = StatusNames(status);
            return real ? $"{end.A[0]:X8} {end.E[0]:X8} {end.A[1]:X8} {end.E[1]:X8} {memory[0]:X8} {set}" : $"{end.X[0]:X8} {end.E[0]:X8} {end.X[1]:X8} {end.E[1]:X8} {memory[0]:X8} {set}";
        }

        private static string StatusNames(ulong status)
        {
            string set = "";
            for (int i = 0; i < Bits.Length; i++)
            {
                set += (status >> Bits[i] & 1) != 0 ? Names[i] : "";
            }

            return set;
        }
    }
}
