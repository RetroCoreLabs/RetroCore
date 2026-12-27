//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using MemCell = RetroCore.CPU.Microcode.ND500UC.Tests.OracleRunner.MemCell;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// MILESTONE 7: the HOST-MATH CROSS-CHECK axis for the float family - the
    /// third oracle axis (survey §1.2, the ND-5000
    /// FppHostMathCrossCheckTests pattern, its directive quoted at :21-23):
    /// 1. RUN the macro instruction on the microword engine ALONE - golden.
    /// 2. DECODE the golden bits back to a host double via the ND codec.
    /// 3. ASSERT closeness to C# double truth with a relative tolerance, and
    ///    cross-check the flags (Z == (truth==0), S == (truth&lt;0)).
    /// The differential oracle is blind exactly where both engines share a
    /// bug; this axis is independent of the functional CPU entirely.
    /// </summary>
    [TestFixture]
    public class FloatHostMathCrossCheckTests
    {
        private const uint LocalBase = 0x6000;

        /// <summary>Relative tolerance for single precision (22-bit mantissa
        /// ~= 6.6 decimal digits; the ND5000 axis used 1e-5 - :53).</summary>
        private const double FloatRelTol = 1e-5;

        private static uint F(double v)
        {
            return Float500.FromDouble(v, out _, out _);
        }

        private static OracleState Seed()
        {
            OracleState s = new OracleState
            {
                L = 0x00051111,
                B = LocalBase,
                R = 0x6800,
            };
            return s;
        }

        /// <summary>Runs one register-register float op on the microword engine
        /// alone and checks the delivered A1 against host truth.</summary>
        private static void CheckOp(byte opcode, double x, double y, double truth, string name)
        {
            OracleState s = Seed();
            s.A[0] = F(x);
            s.A[1] = F(y);
            OracleState result = OracleRunner.RunMicroOnly(new byte[] { opcode, 0xD1 }, s, null, null, out _);

            double got = Float500.ToDouble(result.A[0]);
            if (truth == 0.0)
            {
                Assert.That(got, Is.EqualTo(0.0), $"{name}: exact zero expected");
            }
            else
            {
                double relErr = Math.Abs(got - truth) / Math.Abs(truth);
                Assert.That(relErr, Is.LessThan(FloatRelTol),
                    $"{name}: golden {got} vs host truth {truth} (rel err {relErr})");
            }
            // Flag cross-check against TRUTH, not against any emulator.
            Assert.That(result.Zro, Is.EqualTo(truth == 0.0 ? 1 : 0), $"{name}: Z == (truth==0)");
            Assert.That(result.Sgn, Is.EqualTo(truth < 0.0 ? 1 : 0), $"{name}: S == (truth<0)");
            Assert.That(result.Cry, Is.Zero, $"{name}: ST,SAVF C := 0 always");
        }

        /// <summary>F+ against host addition truth.</summary>
        [Test]
        public void HostMath_FAdd()
        {
            CheckOp(0x58, 1.0, 2.0, 3.0, "1+2");
            CheckOp(0x58, 0.1, 0.2, 0.1 + 0.2, "0.1+0.2");
            CheckOp(0x58, -1.0, 1.0, 0.0, "-1+1");
            CheckOp(0x58, 12345.678, -345.678, 12345.678 - 345.678, "12345.678-345.678");
            CheckOp(0x58, 1e30, 1e30, 2e30, "1e30+1e30");
            CheckOp(0x58, -2.5, -0.5, -3.0, "-2.5-0.5");
        }

        /// <summary>F- against host subtraction truth.</summary>
        [Test]
        public void HostMath_FSub()
        {
            CheckOp(0x64, 5.0, 3.0, 2.0, "5-3");
            CheckOp(0x64, 3.0, 5.0, -2.0, "3-5");
            CheckOp(0x64, 2.5, 2.5, 0.0, "2.5-2.5");
            CheckOp(0x64, -1.0, -2.0, 1.0, "-1-(-2)");
        }

        /// <summary>F* against host multiplication truth.</summary>
        [Test]
        public void HostMath_FMul()
        {
            CheckOp(0x70, 1.5, 2.0, 3.0, "1.5*2");
            CheckOp(0x70, -2.5, 3.0, -7.5, "-2.5*3");
            CheckOp(0x70, -1.25, -4.0, 5.0, "-1.25*-4");
            CheckOp(0x70, 0.0, 55.5, 0.0, "0*55.5");
            CheckOp(0x70, 3.14159, 2.71828, 3.14159 * 2.71828, "pi*e");
        }

        /// <summary>F/ against host division truth - through the REAL
        /// ARMULA/BRMULP/APIMUL pipeline and the 001105B collect.</summary>
        [Test]
        public void HostMath_FDiv()
        {
            CheckOp(0x7C, 6.0, 3.0, 2.0, "6/3");
            CheckOp(0x7C, 1.0, 3.0, 1.0 / 3.0, "1/3");
            CheckOp(0x7C, -7.5, 2.5, -3.0, "-7.5/2.5");
            CheckOp(0x7C, 0.0, 5.0, 0.0, "0/5");
            CheckOp(0x7C, 355.0, 113.0, 355.0 / 113.0, "355/113");
        }

        /// <summary>
        /// F+ beyond the IEEE-float range. The ND format's 9-bit exponent carries
        /// values to about 5.8e76, so 3e38+3e38 = 6e38 is REPRESENTABLE and must not
        /// overflow.
        /// </summary>
        /// <remarks>
        /// <para>POLICY REVERSED 2026-09-05. This used to assert the opposite - that
        /// O was SET - documenting a deliberate choice to compute float add/subtract
        /// through a host `float` so the engine matched the functional CPU
        /// bit-for-bit. Its own text recorded the doubt: "the real ARITH boards'
        /// native-range answer (6e38, no overflow) is UNVERIFIED".</para>
        /// <para>Three things now point the other way. The format documents the
        /// 9-bit exponent, so the narrowing throws away range the hardware plainly
        /// has. The engine was never consistent about it - MulFloat, MulADouble and
        /// Compare all use a host double, so only add/subtract/divide narrowed, and
        /// F TEST (EX,DIFF) flushed tiny operands to zero while F COMP
        /// (EX,COMPARE) did not. And it is measurably wrong: removing the narrowing
        /// moved the golden sweep from 23313 to 23330 match. Better against the
        /// corpus AND truer to the format, which is not a trade at all.</para>
        /// <para>STILL UNVERIFIED against real hardware, exactly as before - what
        /// changed is which way the unverified choice leans, and the evidence for
        /// it.</para>
        /// </remarks>
        [Test]
        public void HostMath_FAdd_BeyondFloatRange_ReportOnly()
        {
            OracleState s = Seed();
            s.A[0] = F(3e38);
            s.A[1] = F(3e38);
            OracleState result = OracleRunner.RunMicroOnly(new byte[] { 0x58, 0xD1 }, s, null, null, out _);
            TestContext.Out.WriteLine(
                $"3e38+3e38 -> bits {result.A[0]:X8} (value {Float500.ToDouble(result.A[0])}), O={result.Ovfl}");
            Assert.That(result.Ovfl, Is.EqualTo(0),
                "6e38 is inside the ND 9-bit exponent range, so the add must NOT overflow");
            Assert.That(Float500.ToDouble(result.A[0]), Is.EqualTo(6e38).Within(1e32),
                "and the value must be the real sum, not a saturated maximum");
        }

        /// <summary>F INCR (memory) against host truth: value + 1.0 written
        /// back to the operand cell through the plain-MEMRQ collect 001110B.</summary>
        [Test]
        public void HostMath_FIncr()
        {
            double[] values = { 2.5, -1.0, 0.0, 1e10, -0.25 };
            for (int i = 0; i < values.Length; i++)
            {
                OracleState s = Seed();
                OracleRunner.RunMicroOnly(new byte[] { 0x50, 0xC1, 0x14 }, s,
                    new MemCell[] { new MemCell(LocalBase + 0x14, 4, F(values[i])) },
                    new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0) }, out uint[] memVals);
                double truth = values[i] + 1.0;
                double got = Float500.ToDouble(memVals[0]);
                if (truth == 0.0)
                {
                    Assert.That(got, Is.EqualTo(0.0), $"INCR {values[i]}: exact zero");
                }
                else
                {
                    double relErr = Math.Abs(got - truth) / Math.Abs(truth);
                    Assert.That(relErr, Is.LessThan(FloatRelTol), $"INCR {values[i]}: {got} vs {truth}");
                }
            }
        }

        /// <summary>The codec round-trips the init-path constants - the format
        /// pin (+1.0 = 0x40400000, -1.0 = 0xC0400000, 0.0 = all-zero).</summary>
        [Test]
        public void Codec_InitConstants_RoundTrip()
        {
            Assert.That(F(1.0), Is.EqualTo(0x40400000u), "+1.0 (the AM#6 init constant, CS 000636)");
            Assert.That(F(-1.0), Is.EqualTo(0xC0400000u), "-1.0 (the AM#4 init constant, CS 000633)");
            Assert.That(F(0.0), Is.EqualTo(0u), "0.0 (the AD#5 init constant)");
            Assert.That(Float500.ToDouble(0x40400000u), Is.EqualTo(1.0));
            Assert.That(Float500.ToDouble(0xC0400000u), Is.EqualTo(-1.0));
        }
    }
}
