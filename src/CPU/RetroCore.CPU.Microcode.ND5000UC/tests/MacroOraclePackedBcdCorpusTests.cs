//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// PADD (packed-BCD add) oracle adjudication (axis B). Packed BCD (PADD/PADDR/PSUB/PSUBR/
    /// PMPY/PMPYR + PPACK/PUPACK/PCOMP) was the LARGEST remaining diverging family in the JSON
    /// differential sweep (~1296 vectors), every one reported as the single flag "Z=1!=0".
    ///
    /// <para><b>Adjudication (2026-07-23):</b> the correct Z semantics are, per the ND-500
    /// Reference Manual §17.2 (PADD) / §17.3 (PSUB) / §17.4 (PMPY) and the real B30 microcode
    /// ADDBCD @002043 -> ADDBCD1 @020533 -> BCD_ADD_RND @021717 (<c>ST,SAVA</c>):
    /// <c>&lt;sum&gt; == 0 -&gt; Z</c>, <c>&lt;sum&gt;.signbit -&gt; S</c>, C CLEARED, O CLEARED,
    /// K UNCHANGED. The functional <see cref="RetroCore.CPU.ND500.CpuND500"/> answer key
    /// implements exactly this (verified below: 5+3=8 -&gt; Z=0, 0+0=0 -&gt; Z=1, and it stores the
    /// correct packed result). So on Z the FUNCTIONAL side is CORRECT.</para>
    ///
    /// <para><b>Root of the sweep divergence:</b> unlike LIND (where the functional was the buggy
    /// side), here the MICROWORD is the incomplete side, but the "Z=1!=0" label was MISLEADING.
    /// The golden corpus operands (B.100/B.200/B.300) all read UNINITIALISED memory, so the loaded
    /// string descriptors have <c>BaseAddress == 0</c> -&gt; <see cref="RetroCore.CPU.ND500.StringDescriptor.IsValid"/>
    /// fails -&gt; the functional raises an IVO trap, returns 0, and its <c>Z = (result==0)</c>
    /// defaults to Z=1. The microword, running the real (but not-yet-fully-modelled) BCD/string
    /// digit loop, leaves Z=0 and also stores 0 - so on those DEGENERATE vectors memory agrees and
    /// only the functional's trap-artifact Z=1 shows as a diff. When the SAME instruction is given
    /// VALID descriptors with a genuine non-zero sum, the divergence is NOT the Z flag at all: the
    /// functional computes and stores the correct packed sum (5+3=8, 12+34=46) while the microword
    /// stores 0 - i.e. the microword does not yet execute packed-BCD arithmetic. Making it do so is
    /// the open G,OPSTRD / string-operand + BCD digit-loop feature (skill nd5000-microcode "still
    /// open" list), a large multi-turn change, NOT a low-risk Z-flag fix.</para>
    ///
    /// <para><b>Golden vectors:</b> their Z=1 coincides with the correct "sum==0 -&gt; Z" for the
    /// zero result they (degenerately) produce, so they are NOT stale in the LIND sense; but they
    /// never exercise real BCD arithmetic (all invalid descriptors) and are therefore a WEAK BCD
    /// oracle. A proper BCD corpus needs VALID descriptors with non-zero results (as built here).</para>
    ///
    /// <para>This test HARD-asserts the answer-key (functional) Z semantics from the manual, and
    /// PINS the current microword gap (stores 0 for a valid non-zero packed add). When the
    /// microword BCD/string engine lands, the pinned diverge assertion flips and this test must be
    /// updated to a full micro==functional match.</para>
    /// </summary>
    [TestFixture]
    public class MacroOraclePackedBcdCorpusTests
    {
        // PADD 0xFEB0 with three B-relative descriptor operands: b.0, b.8, b.16.
        // b.0 = 0x40 ; b.N = 0xC1,N (the operand encoding used by the LIND corpus test).
        private static readonly byte[] PaddValid =
            new byte[] { 254, 176, 0x40, 0xC1, 8, 0xC1, 16 };
        private const uint BaseB = 8192;

        // Descriptor flags word: SGN = Unsigned (4) at bits 26-24, scale factor SC = 0 at bits
        // 23-16, field width FW = 2 digits at bits 15-0 -> (4 << 24) | 2 = 0x04000002. Two decimal
        // digits pack into one byte.
        //
        // FIELD-LAYOUT CORRECTION 2026-09-21. This constant used to put FW at bits 17-13, which
        // gave 0x04004000 - an FW of 16384 under the real layout, far outside the 0..31 the
        // hardware allows (the B30 reads FW as 001022B AND 37B, five bits). The manual gives the
        // descriptor on pp.339-340: SGN 26-24, SC 23-16 as a two's complement BYTE, FW 15-0.
        // With the wrong width the corrected ND500DecimalUnit read a 16 KB operand and the
        // 0+0 case stopped reporting Z=1, which is what made this test fail - the input was
        // wrong, not the Z rule.
        private const uint Flags = 0x04000002u;

        // The result byte lives at B+80; the ND-500/microword see big-endian bytes.
        private const uint ResultAddr = BaseB + 80;

        private static MacroInstructionOracle.MemCell[] BuildSeed(byte dataA, byte dataB)
        {
            List<MacroInstructionOracle.MemCell> seed = new List<MacroInstructionOracle.MemCell>();
            // Three 8-byte descriptors: flags/count word + base-address word.
            seed.Add(new MacroInstructionOracle.MemCell(BaseB + 0, 4, Flags));
            seed.Add(new MacroInstructionOracle.MemCell(BaseB + 4, 4, BaseB + 64));
            seed.Add(new MacroInstructionOracle.MemCell(BaseB + 8, 4, Flags));
            seed.Add(new MacroInstructionOracle.MemCell(BaseB + 12, 4, BaseB + 72));
            seed.Add(new MacroInstructionOracle.MemCell(BaseB + 16, 4, Flags));
            seed.Add(new MacroInstructionOracle.MemCell(BaseB + 20, 4, BaseB + 80));
            // Packed-BCD operand data (1 byte each for FW=2 unsigned) + zeroed result cell.
            seed.Add(new MacroInstructionOracle.MemCell(BaseB + 64, 1, dataA));
            seed.Add(new MacroInstructionOracle.MemCell(BaseB + 72, 1, dataB));
            seed.Add(new MacroInstructionOracle.MemCell(BaseB + 80, 1, 0));
            return seed.ToArray();
        }

        /// <summary>
        /// The functional answer key must implement the Manual §17.2 packed-add Z semantics
        /// (Z = sum==0). Verified at real values with VALID descriptors: 0+0 -&gt; Z=1, and every
        /// non-zero sum -&gt; Z=0. This is the hard, manual-anchored assertion of the CORRECT flag.
        /// </summary>
        [Test]
        public void Padd_Functional_ZMatchesManual_Sec172()
        {
            // Valid-zero packed add: 0 + 0 = 0 -> Z=1 (Manual §17.2 "sum == 0 -> Z").
            MacroOracleState zero = MacroInstructionOracle.RunFunctionalOnly(
                PaddValid, new MacroOracleState(), BaseB, BuildSeed(0x00, 0x00), null);
            Assert.That(zero.Zro, Is.EqualTo(1),
                "PADD 0+0: functional Z must be 1 (Manual §17.2: sum==0 -> Z)");

            // Non-zero packed add: 5 + 3 = 8 -> Z=0.
            MacroOracleState nz = MacroInstructionOracle.RunFunctionalOnly(
                PaddValid, new MacroOracleState(), BaseB, BuildSeed(0x05, 0x03), null);
            Assert.That(nz.Zro, Is.EqualTo(0),
                "PADD 5+3=8: functional Z must be 0 (non-zero sum)");

            // Two-digit non-zero: 12 + 34 = 46 -> Z=0.
            MacroOracleState nz2 = MacroInstructionOracle.RunFunctionalOnly(
                PaddValid, new MacroOracleState(), BaseB, BuildSeed(0x12, 0x34), null);
            Assert.That(nz2.Zro, Is.EqualTo(0),
                "PADD 12+34=46: functional Z must be 0 (non-zero sum)");
        }

        /// <summary>
        /// PIN the current microword gap. The B30 packed-BCD body selects its operand with B,BCD,
        /// which OperandRouter.ReadB does not implement, so the microword engine THROWS before it
        /// can produce a result at all. That is the open feature this pins.
        ///
        /// Re-adjudicated 2026-09-21. The pin used to read "the microword stores 0 while the
        /// functional stores the correct sum", which was never the real gap: the test descriptor had
        /// its field width at bits 17-13, so it decoded as 16384 and the microcode bailed out long
        /// before the BCD hardware. With the descriptor corrected (see the Flags constant) the
        /// engine walks into the real body and the missing operand select is what stops it.
        ///
        /// When the microword BCD/string engine lands, this test throws nothing and FAILS here - at
        /// which point convert the whole fixture to a full micro==functional match (r.Diff empty)
        /// across zero and non-zero sums.
        /// </summary>
        [Test]
        public void Padd_Microword_MatchesFunctional_AcrossZeroAndNonZero()
        {
            // History: this was Padd_Microword_PackedAdd_StillOpen_Pinned, which asserted that
            // EVERY PADD threw on the missing B,BCD operand select. The descriptor-address fixes
            // (c7267ea1d, c7ba59a5d) let the non-zero sums through, and implementing B,BCD let
            // the zero sum through too, so the pin is gone and this is the full match its own
            // comment always asked for. Manual 17.2: sum == 0 -> Z.
            (byte a, byte b, int expectedZ)[] cases =
            {
                (0x00, 0x00, 1),
                (0x05, 0x03, 0),
                (0x12, 0x34, 0),
            };

            foreach ((byte a, byte b, int expectedZ) in cases)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(
                    PaddValid, new MacroOracleState(), BaseB, BuildSeed(a, b), null);

                Assert.That(r.Diff, Is.Empty,
                    $"PADD {a:X2}+{b:X2}: the microword engine must match the functional one");
                Assert.That(r.Micro.Zro, Is.EqualTo(expectedZ),
                    $"PADD {a:X2}+{b:X2}: Z (Manual 17.2, sum == 0 -> Z)");
            }
        }
    }
}
