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
    /// What the ND float encoders do with a host NaN.
    /// </summary>
    /// <remarks>
    /// <para>The ND single and double formats have NO NaN encoding - exponent field 0 means exactly
    /// zero and there is no reserved pattern (ND-05.009.4 ch.7.2.5). So a host NaN reaching an
    /// encoder is a value the machine cannot represent, and the only honest answers are to refuse it
    /// or to know what the hardware does instead.</para>
    /// <para>These tests record the behaviour first, because the interesting question is whether a
    /// NaN can reach the encoder at all on a live path. If it cannot, a guard costs nothing and
    /// removes a landmine; if it can, the guard converts a silent wrong answer into a loud one.</para>
    /// </remarks>
    [TestFixture]
    public sealed class NanEncodingTests
    {
        /// <summary>
        /// The single encoder refuses a NaN rather than answering negative zero.
        /// </summary>
        /// <remarks>
        /// Before the guard this returned bits <c>0x80000000</c> with <c>underflow = true</c> -
        /// measured 2026-09-28.
        /// </remarks>
        [Test]
        public void FromDouble_Nan_Throws()
        {
            var ex = Assert.Throws<System.NotImplementedException>(
                () => Float500.FromDouble(double.NaN, out bool _, out bool _));
            Assert.That(ex!.Message, Does.Contain("FromDouble"), "the message names the encoder");
            Assert.That(ex.Message, Does.Contain("no NaN encoding"), "and says why it cannot be encoded");
        }

        /// <summary>
        /// The double-pair encoder refuses a NaN too.
        /// </summary>
        [Test]
        public void PairFromDouble_Nan_Throws()
        {
            Assert.Throws<System.NotImplementedException>(
                () => Float500.PairFromDouble(double.NaN, out uint _, out uint _, out bool _, out bool _));
        }

        /// <summary>
        /// Negative NaN too, since the sign path is separate - and it was the one that revealed the
        /// old behaviour returned NEGATIVE zero for both signs.
        /// </summary>
        [Test]
        public void FromDouble_NegativeNan_Throws()
        {
            Assert.Throws<System.NotImplementedException>(
                () => Float500.FromDouble(-double.NaN, out bool _, out bool _));
        }

        /// <summary>
        /// Can the float unit produce a NaN at all from representable ND operands? Each candidate
        /// route is tried and reported.
        /// </summary>
        [Test]
        public void CanTheUnitEvenProduceANan()
        {
            var unit = new ExtArith();

            // Max ND double both sides, multiplied: the largest magnitude this unit can reach.
            uint maxMost = Float500.Exp | Float500.Mant;
            const uint MaxLeast = 0xFFFFFFFFu;
            unit.ArithDouble(2, maxMost, MaxLeast, maxMost, MaxLeast);
            TestContext.Out.WriteLine(
                $"DIAG: max * max -> most=0x{unit.Result:X8} FO={unit.FO} FZ={unit.FZ}");

            // Zero divided by zero is the classic NaN route - but the divide arm guards b == 0.
            unit.ArithDouble(3, 0, 0, 0, 0);
            TestContext.Out.WriteLine(
                $"DIAG: 0 / 0   -> most=0x{unit.Result:X8} Dz={unit.Dz} FZ={unit.FZ}");

            // Max minus max, and max plus max.
            unit.ArithDouble(1, maxMost, MaxLeast, maxMost, MaxLeast);
            TestContext.Out.WriteLine($"DIAG: max - max -> most=0x{unit.Result:X8} FZ={unit.FZ}");
            unit.ArithDouble(0, maxMost, MaxLeast, maxMost, MaxLeast);
            TestContext.Out.WriteLine($"DIAG: max + max -> most=0x{unit.Result:X8} FO={unit.FO}");

            TestContext.Out.WriteLine(
                "DIAG: PairToDouble cannot return an infinity (the ND maximum decodes to 2^255), and "
                + "the divide arm guards a zero divisor, so the usual NaN routes are closed. That is "
                + "a statement about THESE routes, not a proof that no path exists.");
            Assert.Pass("recorded above");
        }
    }
}
