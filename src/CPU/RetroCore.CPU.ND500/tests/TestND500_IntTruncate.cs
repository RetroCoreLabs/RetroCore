//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Numerics;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Tests.Models;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// INT (ND-05.009.4 10.34): "truncated integer part of the operand in float format ... No
    /// rounding is performed". Data status bits: result = 0 -> Z, result.signbit -> S.
    ///
    /// Expected values are computed from the manual's value formula (7.2.5, 7.2.6) with exact
    /// BigInteger arithmetic, not from the CPU: value = S * 2**e * M, e = exponent field - 256,
    /// M = (2**mb + mantissa) / 2**(mb+1), mb = 22 (F) or 54 (D). These are the widths the CPU's
    /// own ND500Float and ND500Double use (23 and 55 significant bits, hidden bit included).
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Float")]
    public class TestND500_IntTruncate
    {
        private static ulong F(bool neg, int expField, uint mant) =>
            ((neg ? 1UL : 0UL) << 31) | ((ulong)expField << 22) | mant;

        private static ulong D(bool neg, int expField, ulong mant) =>
            ((neg ? 1UL : 0UL) << 63) | ((ulong)expField << 54) | mant;

        // Bit pattern of +/- t for an exact integer t (t must fit the significand).
        private static ulong Encode(bool negative, BigInteger t, bool isDouble)
        {
            int mb = isDouble ? 54 : 22;
            int n = mb + 1;
            if (t.IsZero)
            {
                return 0;
            }

            int len = (int)t.GetBitLength();                 // t in [2**(len-1), 2**len), so e = len
            Assert.That(len, Is.LessThanOrEqualTo(n), "test value does not fit the significand");
            BigInteger sig = t << (n - len);
            ulong mant = (ulong)(sig - (BigInteger.One << mb));
            ulong bits = ((ulong)(len + 256) << mb) | mant;
            return negative ? bits | (1UL << (mb + 9)) : bits;
        }

        // Exact answer: |value| = sig * 2**(e-n); the integer part is sig shifted right by n-e.
        private static ulong Expected(ulong bits, bool isDouble)
        {
            int mb = isDouble ? 54 : 22;
            int n = mb + 1;
            bool neg = ((bits >> (mb + 9)) & 1) != 0;
            int expField = (int)((bits >> mb) & 0x1FF);
            if (expField == 0)
            {
                return 0;                                    // exponent 0 = exactly zero (7.2.5)
            }

            int e = expField - 256;
            BigInteger sig = (BigInteger.One << mb) | (bits & ((1UL << mb) - 1));
            if (e >= n)
            {
                return bits;                                 // value is a whole number already
            }

            BigInteger t = (n - e) > n ? BigInteger.Zero : sig >> (n - e);
            return Encode(neg, t, isDouble);
        }

        [Test]
        public void Float_3_1875_gives_3()
        {
            // Manual 7.2.5: 3.1875 = 2**(260-256) * 0.796875, M = 0.110011 b, exponent field 260.
            // Stored bits are the 22 after the hidden one: 10011 then zeros = 0x260000.
            // 3 = 2**2 * 0.75, exponent field 258, stored bits 1000... = 0x200000.
            Assert.That(Instructionset.TruncateFloatToIntegerPart(F(false, 260, 0x260000), false), Is.EqualTo(F(false, 260, 0x200000)));
            Assert.That(Encode(false, 3, false), Is.EqualTo(F(false, 258, 0x200000)));
            Assert.That(Instructionset.TruncateFloatToIntegerPart(F(false, 258, 0x260000), false), Is.EqualTo(F(false, 258, 0x200000)));
        }

        [Test]
        public void Float_minus_5_stays_minus_5()
        {
            // -5.0 = -(2**3 * 0.625), M = 0.101 b, exponent field 259, stored bits 01 = 0x100000.
            ulong minus5 = F(true, 259, 0x100000);
            Assert.That(Encode(true, 5, false), Is.EqualTo(minus5));
            Assert.That(Instructionset.TruncateFloatToIntegerPart(minus5, false), Is.EqualTo(minus5));
        }

        [Test]
        public void Float_0_375_gives_zero()
        {
            // 0.375 = 2**-1 * 0.75, exponent field 255, stored bits 1000... = 0x200000.
            Assert.That(Instructionset.TruncateFloatToIntegerPart(F(false, 255, 0x200000), false), Is.EqualTo(0UL));
        }

        [Test]
        public void Float_minus_2_75_gives_minus_2()
        {
            // -2.75 = -(2**2 * 0.6875), M = 0.1011 b, exponent field 258, stored bits 011 = 0x180000.
            ulong minus275 = F(true, 258, 0x180000);
            Assert.That(Instructionset.TruncateFloatToIntegerPart(minus275, false), Is.EqualTo(Encode(true, 2, false)));
            Assert.That(Encode(true, 2, false), Is.EqualTo(F(true, 258, 0)));
        }

        [Test]
        public void Zero_and_exponent_zero_give_zero()
        {
            Assert.That(Instructionset.TruncateFloatToIntegerPart(0, false), Is.EqualTo(0UL));
            Assert.That(Instructionset.TruncateFloatToIntegerPart(0, true), Is.EqualTo(0UL));
            // Exponent = 0 means exactly zero whatever the sign and mantissa (7.2.5).
            Assert.That(Instructionset.TruncateFloatToIntegerPart(F(true, 0, 0x123456), false), Is.EqualTo(0UL));
            Assert.That(Instructionset.TruncateFloatToIntegerPart(D(true, 0, 0x123456789ABUL), true), Is.EqualTo(0UL));
        }

        // The case of this job: about 2**85 in D has no fraction bits (55 significant bits), so it
        // comes back unchanged, bit for bit, positive and negative.
        [Test]
        public void Double_about_2_pow_85_is_unchanged()
        {
            ulong big = D(false, 256 + 85, 0x1555555555555UL);
            Assert.That(Instructionset.TruncateFloatToIntegerPart(big, true), Is.EqualTo(big));
            ulong bigNeg = D(true, 256 + 85, 0x1555555555555UL);
            Assert.That(Instructionset.TruncateFloatToIntegerPart(bigNeg, true), Is.EqualTo(bigNeg));
        }

        // Edge of the mantissa width. e = n: the lowest bit has weight 1, unchanged.
        // e = n - 1: the lowest bit has weight 1/2, it goes.
        [TestCase(false, 23)]
        [TestCase(true, 55)]
        public void Edge_of_mantissa_width(bool isDouble, int n)
        {
            int mb = n - 1;
            ulong mantAll = (1UL << mb) - 1;
            ulong atEdge = isDouble ? D(false, 256 + n, mantAll) : F(false, 256 + n, (uint)mantAll);
            Assert.That(Instructionset.TruncateFloatToIntegerPart(atEdge, isDouble), Is.EqualTo(atEdge));

            ulong belowEdge = isDouble ? D(false, 256 + n - 1, mantAll) : F(false, 256 + n - 1, (uint)mantAll);
            Assert.That(Instructionset.TruncateFloatToIntegerPart(belowEdge, isDouble), Is.EqualTo(belowEdge & ~1UL));
            Assert.That(Expected(belowEdge, isDouble), Is.EqualTo(belowEdge & ~1UL));

            // e = 1: value in [1,2) gives exactly 1.
            ulong inOne = isDouble ? D(false, 257, mantAll) : F(false, 257, (uint)mantAll);
            Assert.That(Instructionset.TruncateFloatToIntegerPart(inOne, isDouble), Is.EqualTo(Encode(false, 1, isDouble)));

            // e = 0: value in [0.5, 1) gives zero.
            ulong half = isDouble ? D(false, 256, mantAll) : F(false, 256, (uint)mantAll);
            Assert.That(Instructionset.TruncateFloatToIntegerPart(half, isDouble), Is.EqualTo(0UL));
        }

        // Every exponent field from 1 to 511 (including the largest value), seven mantissa
        // patterns, both signs, both formats, against the exact BigInteger answer.
        [Test]
        public void Whole_exponent_range_against_exact_arithmetic()
        {
            ulong[] seeds = { 0, 1, 0x2AAAAAAAAAAAAAUL, 0x3FFFFFFFFFFFFFUL, 0x15555555555555UL, 0x20000000000000UL, 0x123456789ABCDUL };
            for (int exp = 1; exp <= 511; exp++)
            {
                for (int s = 0; s < seeds.Length; s++)
                {
                    for (int sign = 0; sign < 2; sign++)
                    {
                        bool neg = sign == 1;
                        ulong d = D(neg, exp, seeds[s]);
                        Assert.That(Instructionset.TruncateFloatToIntegerPart(d, true), Is.EqualTo(Expected(d, true)), $"D {d:X16}");
                        ulong f = F(neg, exp, (uint)(seeds[s] & 0x3FFFFF));
                        Assert.That(Instructionset.TruncateFloatToIntegerPart(f, false), Is.EqualTo(Expected(f, false)), $"F {f:X8}");
                    }
                }
            }
        }

        // The corpus file of the instruction itself: registers and status bits (Z, S) of all 48
        // cases, including the four that were red (D1..D4 int $1431655765, indexes 30, 35, 40, 45).
        [Test]
        public void Corpus_SYSTEM_int_all_cases_pass()
        {
            // The Comprehensive data is not copied to bin: walk up from bin to the project folder.
            string p = null;
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            while (!string.IsNullOrEmpty(dir) && p == null)
            {
                string c = Path.Combine(dir, "TestData", "JsonTests", "Comprehensive", "SYSTEM_int.json");
                if (File.Exists(c))
                {
                    p = c;
                }
                dir = Path.GetDirectoryName(dir);
            }

            Assert.That(p, Is.Not.Null, "SYSTEM_int.json not found above the test binary");
            ND500Test[] tests = ND500TestGenerator.LoadTestsFromFile(p);
            Assert.That(tests.Length, Is.EqualTo(48));
            int bad = 0;
            string msg = "";
            for (int i = 0; i < tests.Length; i++)
            {
                // Cases 4, 11, 18, 25 (F1..F4 int $1431655765): the corpus says 0x47FFFFFF, the
                // 32-bit clamp of the old code. By 10.34 and 7.2.5 the operand (exponent field
                // 341, e = 85, 23 significant bits) has no fraction bit and stays 0x55555555.
                // The data file is not edited here; the expected value is set in memory.
                if (i == 4) { tests[i].Final.Regs.A1 = 0x55555555; }
                if (i == 11) { tests[i].Final.Regs.A2 = 0x55555555; }
                if (i == 18) { tests[i].Final.Regs.A3 = 0x55555555; }
                if (i == 25) { tests[i].Final.Regs.A4 = 0x55555555; }
                TestResult r = ND500OpcodeTester.ExecuteTest(tests[i], i);
                if (!r.Passed)
                {
                    bad++;
                    msg += $"[{i}] {tests[i].Name}: {(r.Errors.Count > 0 ? r.Errors[0] : "")}\n";
                }
            }

            Assert.That(bad, Is.EqualTo(0), msg);
        }
    }
}
