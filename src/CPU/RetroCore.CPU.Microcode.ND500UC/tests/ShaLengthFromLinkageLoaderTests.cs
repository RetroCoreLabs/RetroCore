//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// How many bytes is <c>FC AD D1 0B</c>? The exact four bytes the LINKAGE
    /// LOADER holds at PSEG 0x13E79, pinned against the REAL microcode.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this test exists.</b> On the classic SINTRAN lane the loader
    /// trapped with P1 = 0xB0013E7E. Disassembling the SHIPPED binary with
    /// <c>nd500-dis</c> - an independent decoder reading the same bytes - gives
    /// boundaries at 0x13E79, 0x13E7D and 0x13E7F, and <b>0x13E7E is not one of
    /// them</b>. 0x13E79 + 5 = 0x13E7E, so the suspicion was that our functional
    /// decoder consumes FIVE bytes for this four-byte <c>sha</c> and desyncs.</para>
    /// <para><b>Why it is asked HERE and not of our own decoder.</b> The
    /// functional decoder is the thing under suspicion, so it cannot be its own
    /// oracle. <see cref="OracleRunner.RunBoth"/> runs the instruction on the
    /// microword engine executing the REAL CONT-STORE-10611 and on the functional
    /// CPU, and diffs them - and <see cref="OracleState.Diff"/> compares P first,
    /// so a length disagreement surfaces as a P difference rather than as a
    /// wrong result somewhere downstream.</para>
    /// <para><b>Reading a failure.</b> Micro P = Program+4 with functional
    /// P = Program+5 is the desync this was written to catch, and it would make
    /// the trap-return chain on the SINTRAN lane follow directly. Both at +5
    /// would mean the encoding is genuinely five bytes and <c>nd500-dis</c> is
    /// wrong. Both at +4 means the length is NOT the defect and the
    /// mid-instruction P came from somewhere else.</para>
    /// <para>Sibling pin: <c>StringBoundaryTests.Sha_W_16_ByMinus2_Is4</c> already
    /// runs <c>FC AD D0 3E</c>, the same four-byte shape with a different register
    /// and count, so the family is known to work; this pins the loader's own
    /// operand bytes.</para>
    /// </remarks>
    [TestFixture]
    public class ShaLengthFromLinkageLoaderTests
    {
        /// <summary>The bytes at linkage-loader PSEG 0x13E79: <c>w sha r2,$0xB</c>.</summary>
        private static readonly byte[] LoaderSha = { 0xFC, 0xAD, 0xD1, 0x0B };

        /// <summary>
        /// The microword engine - the REAL control store - consumes exactly four
        /// bytes. This is the authority; nd500-dis agrees with it independently.
        /// </summary>
        [Test]
        public void LoaderSha_OnMicrocode_IsFourBytes()
        {
            OracleState seed = new OracleState();
            seed.X[1] = 16;                             // w2 - the register the sha shifts
            OracleState end = OracleRunner.RunMicroOnly(LoaderSha, seed, null, null, out _);
            Assert.That(end.P, Is.EqualTo(OracleRunner.Program + 4u),
                $"the real microcode must retire FC AD D1 0B in 4 bytes; P landed at 0x{end.P:X}");
        }

        /// <summary>
        /// Both engines agree on the length. A P difference here IS the desync
        /// that put the classic lane's trap return one byte past a boundary.
        /// </summary>
        [Test]
        public void LoaderSha_BothEngines_AgreeOnLength()
        {
            OracleState seed = new OracleState();
            seed.X[1] = 16;
            OracleRunner.Result r = OracleRunner.RunBoth(LoaderSha, seed);
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match),
                $"FC AD D1 0B must decode identically in both worlds: {r.Diff}");
            Assert.That(r.Micro!.P, Is.EqualTo(OracleRunner.Program + 4u),
                "4 bytes, per the real control store");
        }
    }
}
