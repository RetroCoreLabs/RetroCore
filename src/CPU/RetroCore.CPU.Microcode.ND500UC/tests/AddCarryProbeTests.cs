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
    /// <c>BY ADD</c> AND THE CARRY FLAG - <c>add2</c> (25) and <c>add3</c> (184) are one class.
    ///
    /// <para><b>The rule.</b> ND-05.009.4 gives the integer add's status bits as
    /// "carry from most significant bit -&gt; C". For a BYTE operand the most significant bit is
    /// bit 7, so C is the carry OUT of bit 7 - whether the unsigned sum exceeded 255.</para>
    ///
    /// <para><b>Why a table and not one case.</b> The sweep prints one sample per shape, and one
    /// sample cannot tell "the engine's carry rule is wrong" from "these two happen to differ
    /// here". Every operand pair the corpus uses for <c>BY1 add2</c> is run, with the unsigned sum
    /// beside it, so the rule each side follows is visible as a pattern. Measuring only the case
    /// under suspicion is how a wrong rule gets confirmed by accident.</para>
    /// </summary>
    [TestFixture]
    public sealed class AddCarryProbeTests
    {
        /// <summary><c>BY1 add2 r1, r2</c> = <c>FC 17 D0 D1</c>, the corpus vector's own bytes.</summary>
        private static readonly byte[] By1Add2 = { 0xFC, 0x17, 0xD0, 0xD1 };

        /// <summary>
        /// The operand pairs the corpus uses, with the C the GOLDEN records for each. The values
        /// are read off the committed vectors, not invented: the generator reduces its wide test
        /// values to a byte, so 0x55555555 arrives as 0x55 and 0xAAAAAAAA as 0xAA.
        /// </summary>
        private static readonly (uint A, uint B, int GoldenC)[] Cases =
        {
            (10, 0, 0),
            (10, 1, 0),
            (80, 127, 0),
            (127, 128, 1),      // sum 255 - NO carry out of bit 7, yet the golden sets C
            (127, 254, 0),      // sum 381 - carry out, and the golden clears it
            (127, 255, 0),      // sum 382 - carry out, cleared
            (127, 0x55, 0),
            (127, 0xAA, 0),     // sum 297 - carry out, cleared
        };

        [Test]
        public void By_add_carry_follows_the_unsigned_overflow_on_the_microword_lane()
        {
            int engineAgreesWithSum = 0, goldenAgreesWithSum = 0, liveFunctionalAgreesWithSum = 0;

            TestContext.Out.WriteLine("BY1 add2 r1, r2   (C should be the carry OUT of bit 7)");
            TestContext.Out.WriteLine("    a    b   sum  >255   golden C   LIVE func C   engine C");
            foreach ((uint a, uint b, int goldenC) in Cases)
            {
                var seed = new OracleState();
                seed.X[0] = a;
                seed.X[1] = b;
                // BOTH lanes, so the committed golden can be compared against the functional CPU
                // AS IT IS TODAY - not just against the microword engine. Add2.cs:98 carries a
                // note that its carry rule was corrected ("CpuND5000UC matches, this engine did
                // not"), so the live functional answer and the frozen one may not be the same.
                OracleRunner.Result r = OracleRunner.RunBoth(By1Add2, seed);

                uint sum = (a & 0xFF) + (b & 0xFF);
                int expected = sum > 0xFF ? 1 : 0;
                int microC = r.Micro?.Cry ?? -1;
                int funcC = r.Functional?.Cry ?? -1;
                if (microC == expected) { engineAgreesWithSum++; }
                if (goldenC == expected) { goldenAgreesWithSum++; }
                if (funcC == expected) { liveFunctionalAgreesWithSum++; }

                TestContext.Out.WriteLine(
                    $"  {a,3}  {b,3}   {sum,3}   {(expected == 1 ? "yes" : "no "),3}"
                    + $"        {goldenC}            {funcC}            {microC}"
                    + (goldenC != funcC ? "   <- the frozen golden differs from the LIVE functional CPU" : ""));
            }

            TestContext.Out.WriteLine(
                $"  matches 'carry out of bit 7':  engine {engineAgreesWithSum}/{Cases.Length},"
                + $"  live functional {liveFunctionalAgreesWithSum}/{Cases.Length},"
                + $"  committed golden {goldenAgreesWithSum}/{Cases.Length}");

            // The load-bearing checks. Both lanes must follow the manual's rule on EVERY pair,
            // not just on the one the sweep happened to print.
            Assert.That(engineAgreesWithSum, Is.EqualTo(Cases.Length),
                "the microword lane's C must be the carry out of bit 7 for every operand pair - "
                + "ND-05.009.4, 'carry from most significant bit -> C'");
            Assert.That(liveFunctionalAgreesWithSum, Is.EqualTo(Cases.Length),
                "and so must the functional CPU as it stands today - Add2.cs:98 computes exactly "
                + "((byte)a + (byte)b) > 0xFF");

            // And the point of the whole fixture: the two LANES agree, so the add-carry
            // divergences are not a lane disagreement at all. The committed golden is the odd one
            // out, because it predates the Add2.cs carry correction.
            Assert.That(goldenAgreesWithSum, Is.LessThan(Cases.Length),
                "if the committed goldens now follow the rule too, the corpus has been "
                + "regenerated and the add2/add3 entries in the sweep table can be dropped");
        }
    }
}
