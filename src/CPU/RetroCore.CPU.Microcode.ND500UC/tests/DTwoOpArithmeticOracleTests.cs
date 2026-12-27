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
    /// B1 (2026-09-04): the 2-operand DOUBLE arithmetic entries `Dn +`
    /// (000052B, opcodes 0x5C-0x5F), `Dn -` (000056B, 0x68-0x6B) and `Dn *`
    /// (000062B, 0x74-0x77), which ORA the destination register PAIR as the A
    /// side and add/subtract/multiply an operand pair into it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// These are the twins of the 3-operand D ADD3/SUB3/MUL3 staging forms
    /// (already verified by <see cref="FLoopiDConstantOracleTests"/> and
    /// <see cref="DTwinXblFamilyOracleTests"/>). The only difference is the
    /// A-side delivery: the 3-op words carry an explicit A select, the 2-op
    /// entries ORA the macro destination register pair - the same
    /// register-pair delivery `Prefetch.ReadRegisterAPair` that D COMP
    /// (EX,DIFF ORA) already used. The EX,SUM and EX,MUL arms had that ORA
    /// path gated off, so a `Dn +` fell through to a silent-0 external result
    /// and CPU-STAT hung in the D normalize loop at 052B / macro-P
    /// 0x08004125 while running its `d4 + $1.0` (opcode 5F CC ..., at file
    /// address 0800411B). Extending the arms to the ORA shape - identical to
    /// EX,DIFF - makes them compute.
    /// </para>
    /// <para><b>Oracle policy</b>: HOST-MATH, micro-only. The functional D
    /// path drops 2 mantissa bits by design (survey §1.6), so it is not a
    /// valid oracle for D; the expected value is computed in host doubles and
    /// the D result pair is decoded with <see cref="Float500.PairToDouble"/>,
    /// the same split the D MULAD/ADD3 family uses.</para>
    /// </remarks>
    [TestFixture]
    public class DTwoOpArithmeticOracleTests
    {
        private const uint LocalBase = 0x6000;

        private static OracleState Seed()
        {
            OracleState s = new OracleState
            {
                L = 0x00051111,
                B = LocalBase,
                R = 0x6800,
            };
            s.X[0] = 0;
            return s;
        }

        /// <summary>Seeds Dn (the AM#n:AL#n pair) with a host double.</summary>
        private static void SeedD(OracleState s, int n, double v)
        {
            Float500.PairFromDouble(v, out uint most, out uint least, out _, out _);
            s.A[n - 1] = most;
            s.E[n - 1] = least;
        }

        /// <summary>Writes an 8-byte ND-500 :D constant (MOST then LEAST,
        /// big-endian) into <paramref name="code"/> at <paramref name="at"/>.</summary>
        private static void PutDConst(byte[] code, int at, double v)
        {
            Float500.PairFromDouble(v, out uint most, out uint least, out _, out _);
            code[at + 0] = (byte)(most >> 24);
            code[at + 1] = (byte)(most >> 16);
            code[at + 2] = (byte)(most >> 8);
            code[at + 3] = (byte)most;
            code[at + 4] = (byte)(least >> 24);
            code[at + 5] = (byte)(least >> 16);
            code[at + 6] = (byte)(least >> 8);
            code[at + 7] = (byte)least;
        }

        /// <summary>Decodes Dn (AM#n:AL#n = A[n-1]:E[n-1]) back to a host double.</summary>
        private static double GetD(OracleState s, int n)
        {
            return Float500.PairToDouble(s.A[n - 1], s.E[n - 1]);
        }

        /// <summary>
        /// D4 + a :D inline constant - CPU-STAT's exact `d4 + $1.0`
        /// (5F CC 40 40 00 00 00 00 00 00) at file address 0800411B, the
        /// instruction the microword lane hung on before B1.
        /// </summary>
        [Test]
        public void DAdd2_Constant_CpuStatIncrement()
        {
            OracleState s = Seed();
            SeedD(s, 4, 2.5);
            byte[] code = new byte[10];
            code[0] = 0x5F;                 // d4 +
            code[1] = 0xCC;                 // :D inline constant operand
            PutDConst(code, 2, 1.0);        // bytes 2..9
            OracleState final = OracleRunner.RunMicroOnly(code, s, null, null, out _);
            double got = GetD(final, 4);
            Assert.That(got, Is.EqualTo(3.5).Within(1e-13),
                $"d4 + $1.0 with D4=2.5 must be 3.5, got {got:R}");
        }

        /// <summary>
        /// D1 + D2, register operands - the differential probe's former
        /// "surfaces as unsupported" case, now computing. Operand byte 0xD1
        /// selects register D2 (the register number is the low nibble + 1, the
        /// same encoding the D MULAD register test uses).
        /// </summary>
        [Test]
        public void DAdd2_RegisterOperand()
        {
            OracleState s = Seed();
            SeedD(s, 1, 2.5);
            SeedD(s, 2, 4.0);
            byte[] code = { 0x5C, 0xD1 };   // d1 + d2 (operand 0xD1 = register D2)
            OracleState final = OracleRunner.RunMicroOnly(code, s, null, null, out _);
            double got = GetD(final, 1);
            Assert.That(got, Is.EqualTo(6.5).Within(1e-13),
                $"d1 + d2 (2.5 + 4.0) must be 6.5, got {got:R}");
        }

        /// <summary>
        /// D1 - D2, register operands (68 D2) - EX,DIFF ORA, already modeled
        /// for D COMP; this pins the arithmetic delivery too.
        /// </summary>
        [Test]
        public void DSub2_RegisterOperand()
        {
            OracleState s = Seed();
            SeedD(s, 1, 10.0);
            SeedD(s, 2, 2.5);
            byte[] code = { 0x68, 0xD1 };   // d1 - d2 (operand 0xD1 = register D2)
            OracleState final = OracleRunner.RunMicroOnly(code, s, null, null, out _);
            double got = GetD(final, 1);
            Assert.That(got, Is.EqualTo(7.5).Within(1e-13),
                $"d1 - d2 (10.0 - 2.5) must be 7.5, got {got:R}");
        }

        /// <summary>
        /// D1 * D2, register operands (74 D2).
        /// </summary>
        [Test]
        public void DMul2_RegisterOperand()
        {
            OracleState s = Seed();
            SeedD(s, 1, 2.5);
            SeedD(s, 2, 4.0);
            byte[] code = { 0x74, 0xD1 };   // d1 * d2 (operand 0xD1 = register D2)
            OracleState final = OracleRunner.RunMicroOnly(code, s, null, null, out _);
            double got = GetD(final, 1);
            Assert.That(got, Is.EqualTo(10.0).Within(1e-13),
                $"d1 * d2 (2.5 * 4.0) must be 10.0, got {got:R}");
        }

        /// <summary>
        /// Full 64-bit precision on the 2-op add - the least halves must carry
        /// through, so the functional lane (2 mantissa bits short) is not the
        /// oracle here.
        /// </summary>
        [Test]
        public void DAdd2_Precision_HostMath()
        {
            double x = 1.0 + System.Math.Pow(2, -40);
            double y = System.Math.Pow(2, -38);
            double truth = x + y;

            OracleState s = Seed();
            SeedD(s, 1, x);
            byte[] code = new byte[10];
            code[0] = 0x5C;                 // d1 +
            code[1] = 0xCC;                 // :D inline constant
            PutDConst(code, 2, y);
            OracleState final = OracleRunner.RunMicroOnly(code, s, null, null, out _);
            double got = GetD(final, 1);
            Assert.That(System.Math.Abs(got - truth), Is.LessThan(System.Math.Abs(truth) * 1e-13),
                $"d1 + $y host-math: truth {truth:R}, got {got:R}");
        }
    }
}
