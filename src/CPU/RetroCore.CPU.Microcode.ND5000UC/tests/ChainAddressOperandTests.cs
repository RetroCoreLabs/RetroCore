//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Locks CHAIN's first operand as an ADDRESS operand: CHAIN loads the operand's EFFECTIVE
    /// ADDRESS into Wn, NOT the memory value stored at that address.
    /// </summary>
    /// <remarks>
    /// <para><b>The bug this exists to catch</b></para>
    /// CHAIN is <c>Wn CHAIN &lt;address/aa/W&gt;, &lt;offset/r/W&gt;, &lt;levels/r/W&gt;</c> (manual
    /// §15.7). Its operation is <c>&lt;address&gt; -&gt; Wn</c> then follow the static-link chain, so
    /// operand 0 is an ADDRESS operand exactly like LADDR's — it contributes its effective address.
    /// The functional cores used to call <c>ReadOperandValue</c> on it, reading the VALUE at the
    /// address (0 for the zeroed corpus memory) instead of the address itself, so the target register
    /// came out 0 while the microword (correct) loaded the EA, e.g. B+100 = 0x2064. Fixed both
    /// functional cores to resolve operand 0 via its effective address (mirroring LADDR).
    /// <para>This is a LIVE oracle case (functional CpuND500 vs microword CpuND5000UC). With levels=0
    /// (no chain memory seeded) CHAIN is the LADDR-equivalent, so the target register must equal the
    /// effective address of operand 0. For this encoding the address resolves to 0x64 (100); the
    /// decisive point is that it is NON-ZERO — the old value-read bug read the (unseeded, zero) memory
    /// at that address and always produced 0. Reference: ND-500 Reference Manual §15.7 (CHAIN), and
    /// Laddr.cs / Laddr.c for the identical address-operand resolution.</para>
    /// </remarks>
    [TestFixture]
    public class ChainAddressOperandTests
    {
        // W1 CHAIN B.100, B.200, B.300 (the exact form the golden corpus exercises): FD 6C 59 72 C2 01 2C.
        // 0xFD6C = W1 CHAIN (target register I1/X1). Operand 0's effective address resolves to 0x64.
        private static readonly byte[] W1Chain = { 0xFD, 0x6C, 0x59, 0x72, 0xC2, 0x01, 0x2C };

        // levels operand reads unseeded memory = 0 -> LADDR-equivalent -> I1 := EA(operand0).
        private const uint ExpectedEa = 0x64;

        [Test]
        public void Chain_LoadsEffectiveAddress_MatchesMicroword()
        {
            MacroOracleState seed = new MacroOracleState();
            seed.B = 0x2000;

            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(W1Chain, seed, 0, null, null);

            // Microword truth: CHAIN (levels=0) loads the EA of the address operand into I1 (=X1).
            Assert.That(r.Micro.X[0], Is.EqualTo(ExpectedEa),
                "microword: CHAIN loads operand-0 effective address (0x64), not the value at it");
            // The functional answer key must now agree (it used to read the value = 0).
            Assert.That(r.Functional.X[0], Is.EqualTo(ExpectedEa),
                "functional: CHAIN must load operand-0 EFFECTIVE ADDRESS (like LADDR), not ReadOperandValue");
            // Guard the whole point: the address is non-zero, so a value-read regression (which returns
            // the zeroed memory at that address) would fail here even if both engines agreed on 0.
            Assert.That(r.Functional.X[0], Is.Not.Zero, "CHAIN must load a real address, not the value at it");
        }
    }
}
