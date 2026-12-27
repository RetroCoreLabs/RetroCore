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
    /// A1 DIVREM adjudication (2026-09-04) of the three golden families the
    /// 2026-09-04 opcode-map fill moved into the microword lane:
    /// <c>ARITHMETIC_neg</c> (2 diverging), <c>ARITHMETIC_rem</c> (480) and
    /// <c>ARITHMETIC__div_</c> (68 new). Full reasoning, control-store quotes
    /// and the <c>staleGoldenFiles</c> lines are in
    /// <c>E:\Dev\Ronny\ND500UC\docs\opcode-map-fill\ADJ-A1-DIVREM-2026-09-04.md</c>.
    /// </summary>
    /// <remarks>
    /// <para><b>Some of these tests are RED on purpose</b> - they state what
    /// the microcode does and fail where the engine does not do it yet. Do NOT
    /// weaken them to match the engine.</para>
    /// <para><b>Gap 1 (REM write-back), FIXED 2026-09-04:</b>
    /// <see cref="Micro_FRem_ZeroDivisor_ForcesZeroRemainder_AndZ"/>,
    /// <see cref="Micro_FRem_HostMath_RemainderInFloatRegister"/> and
    /// <see cref="Micro_DRem_HostMath_RemainderPair"/> were red because
    /// <c>Prefetch500</c>'s <c>RowFlags.RegisterFieldDest</c> ORD arm wrote the
    /// INTEGER register file unconditionally (it was written for
    /// <c>Wn UDIV</c>, the only previous user) and its pair twin had no
    /// register-field route at all. Both were corrected; the three are green.
    /// See §3.2 of the report.</para>
    /// <para><b>Gap 2 (the D divide's dividend), OPEN:</b>
    /// <see cref="Micro_DDiv_DividendIsTheOpcodesRegisterPair"/> and
    /// <see cref="Micro_DDiv_ZeroDivisor_SaturatesTheOpcodesRegister"/> are red
    /// until <c>CpuND500UC.ExecuteExternalOp</c>'s <c>case 0x16</c> (EX,ARMULA,
    /// <c>ExUnit == 1</c>) honours <c>ORA</c> on its A side. See §4.3.</para>
    /// <para><b>Oracle policy</b>: <c>RunMicroOnly</c> throughout. The
    /// functional <c>CpuND500</c> is the thing under adjudication in all three
    /// families, so it is never used as the answer key here; D values are
    /// host math (the functional D unit drops mantissa bits by design - the
    /// DTwoOpArithmeticOracleTests policy).</para>
    /// <para>Operand encodings: short constant = the byte (0x00-0x3F);
    /// absolute 4-byte address = 0xC4 + 4 bytes big-endian.</para>
    /// </remarks>
    [TestFixture]
    public sealed class DivRemAdjudicationTests
    {
        private const uint LocalBase = 0x6000;
        private const uint CellX = 0x6100;              // REM operand 1 / the divisor cell
        private const uint CellY = 0x6110;              // REM operand 2
        private const uint CellQ = 0x6120;              // REM operand 3 (<q>), 8 bytes for the D form

        /// <summary>S1 bit 12 = DZ (StatusRegisters.S1Status.DivideByZero;
        /// ND-05.009.4 §6.5.1). OracleState carries only Z/C/S/O, so the DZ
        /// bit is read straight off the engine through microInspect.</summary>
        private const uint S1DivideByZero = 1u << 12;

        /// <summary>The divide-by-zero saturation the D arm builds:
        /// 001304B `ORCA A,BM#37 B,AM#20` = ~(1&lt;&lt;31) | Rn.most.</summary>
        private const uint DzMost = 0x7FFFFFFFu;

        /// <summary>001305B `F,FONE D,AL#30` - the least half of that pattern.</summary>
        private const uint DzLeast = 0xFFFFFFFFu;

        private static uint F(double v)
        {
            return Float500.FromDouble(v, out _, out _);
        }

        private static OracleState Seed()
        {
            return new OracleState { L = 0x00051111, B = LocalBase, R = 0x6800 };
        }

        private static void SeedD(OracleState s, int n, double v)
        {
            Float500.PairFromDouble(v, out uint most, out uint least, out _, out _);
            s.A[n - 1] = most;
            s.E[n - 1] = least;
        }

        private static double GetD(OracleState s, int n)
        {
            return Float500.PairToDouble(s.A[n - 1], s.E[n - 1]);
        }

        /// <summary>One D pair as two seed cells (most at addr, least at addr+4).</summary>
        private static void PutPair(OracleRunner.MemCell[] cells, int at, uint addr, double v)
        {
            Float500.PairFromDouble(v, out uint most, out uint least, out _, out _);
            cells[at] = new OracleRunner.MemCell(addr, 4, most);
            cells[at + 1] = new OracleRunner.MemCell(addr + 4, 4, least);
        }

        /// <summary>The 0xC4 absolute operand (4-byte address, big-endian).</summary>
        private static void PutAbs(byte[] code, int at, uint addr)
        {
            code[at] = 0xC4;
            code[at + 1] = (byte)(addr >> 24);
            code[at + 2] = (byte)(addr >> 16);
            code[at + 3] = (byte)(addr >> 8);
            code[at + 4] = (byte)addr;
        }

        private static void Close(double got, double truth, string what)
        {
            Assert.That(Math.Abs(got - truth), Is.LessThan(Math.Abs(truth) * 1e-6 + 1e-30),
                $"{what}: got {got:R}, truth {truth:R}");
        }

        private static void CloseD(double got, double truth, string what)
        {
            Assert.That(Math.Abs(got - truth), Is.LessThan(Math.Abs(truth) * 1e-13 + 1e-300),
                $"{what}: got {got:R}, truth {truth:R}");
        }

        // ==================================================================
        // 1. ARITHMETIC_neg - VERDICT 3 (golden wrong), 2 vectors.
        // 000041B latches "Rn == 0"; 001143B's TRUE arm keeps the zero and
        // FALLS INTO 001144B `ALU,OR A,XD,S1 B,BM#6 D,S1` = S1 bit 6 (carry).
        // The golden records C = 0 for `F1 neg` / `D1 neg` of 0.0.
        // ==================================================================

        /// <summary>The whole `neg` divergence in one case: negating float zero
        /// leaves the zero, sets Z, and sets C from 001144B. (The three integer
        /// vectors MATCH the golden at st = 96 = Z|C, so zero-with-carry is not
        /// in dispute for them - only the float entry's hand-set carry is.)</summary>
        [Test]
        public void Micro_FNeg_ZeroSetsCarry_Pin()
        {
            OracleState seed = Seed();
            seed.A[0] = 0;
            OracleState final = OracleRunner.RunMicroOnly(new byte[] { 0x94 }, seed, null, null, out _);
            Assert.Multiple(() =>
            {
                Assert.That(final.A[0], Is.EqualTo(0u), "zero stays zero - no -0 pattern");
                Assert.That(final.Zro, Is.EqualTo(1), "Z set (001143B ST,SAVA on the zero)");
                Assert.That(final.Cry, Is.EqualTo(1), "C set - 001144B `ALU,OR A,XD,S1 B,BM#6 D,S1`");
                Assert.That(final.Sgn, Is.EqualTo(0), "S clear");
            });

            // D1 NEG is the SAME opcode (manual 10.12 gives 224B for both) and
            // the same word - the least half must not acquire a sign either.
            OracleState seedD = Seed();
            OracleState finalD = OracleRunner.RunMicroOnly(new byte[] { 0x94 }, seedD, null, null, out _);
            Assert.Multiple(() =>
            {
                Assert.That(finalD.A[0], Is.EqualTo(0u), "D1 most stays zero");
                Assert.That(finalD.E[0], Is.EqualTo(0u), "D1 least untouched");
                Assert.That(finalD.Cry, Is.EqualTo(1), "C set for the D form too");
            });
        }

        // ==================================================================
        // 2. ARITHMETIC_rem - VERDICT 3 on the Z flag, plus the engine gap the
        // corpus hides. Fn REM -> 000246B, Dn REM -> 000247B (manual 10.33:
        // <q> = int(<x>/<y>), Rn = <x> - <q>*<y>; status Z/S from the
        // REMAINDER, DZ when <y> = 0).
        // ==================================================================

        /// <summary>
        /// The corpus's one and only shape: all 480 vectors read x and y from
        /// cells they never seed, so x = y = 0.0 and every one takes the
        /// divide-by-zero arm 002071B/002072B. The microcode FORCES the
        /// remainder to zero (`ALU,FZRO ORD`) and saves the status from it, so
        /// Z = 1 - the golden records Z = 0 and only DZ.
        /// </summary>
        /// <remarks>RED until the RegisterFieldDest float fix: the remainder
        /// asserts below are the write-back gap (§3.2). The Z assert is the
        /// adjudication and is green today.</remarks>
        [Test]
        public void Micro_FRem_ZeroDivisor_ForcesZeroRemainder_AndZ()
        {
            byte[] code = new byte[17];
            code[0] = 0xFE;
            code[1] = 0x58;                                     // F1 REM (177130B)
            PutAbs(code, 2, CellX);
            PutAbs(code, 7, CellY);
            PutAbs(code, 12, CellQ);
            var mem = new[]
            {
                new OracleRunner.MemCell(CellX, 4, 0u),         // x = 0.0
                new OracleRunner.MemCell(CellY, 4, 0u),         // y = 0.0  -> the DZ arm
                new OracleRunner.MemCell(CellQ, 4, 0xDEADBEEF),
            };
            var check = new[] { new OracleRunner.MemCell(CellQ, 4, 0u) };
            OracleState seed = Seed();
            seed.A[0] = F(1.0);                                 // a live remainder home
            seed.X[0] = 0x1234ABCD;                             // and a live INTEGER I1 to protect
            bool dz = false;
            OracleState final = OracleRunner.RunMicroOnly(code, seed, mem, check, out uint[] vals,
                microInspect: c => dz = (c.Regs.S1 & S1DivideByZero) != 0);

            Assert.Multiple(() =>
            {
                // --- the adjudication: the golden says Z = 0, the microcode says 1 ---
                Assert.That(final.Zro, Is.EqualTo(1), "Z = 1: 002072B `ALU,FZRO ORD ... ST,SAVA` saves status on the forced zero");
                Assert.That(dz, Is.True, "DZ: 002072B jumps to 005221B, which sets S1 bit 12");
                Assert.That(vals[0], Is.EqualTo(DzMost), "<q> := the max pattern (002071B `ALU,ORCA A,BM#37 B,AM#30 MEM,WR4 AA,EA2`)");

                // --- the engine gap the 480 goldens hide: Rn is a FLOAT register ---
                Assert.That(final.A[0], Is.EqualTo(0u), "F1 := 0.0 (002072B ORD) - RED until the RegisterFieldDest float fix");
                Assert.That(final.X[0], Is.EqualTo(0x1234ABCDu), "I1 must NOT be touched by an F-typed ORD");
            });
        }

        /// <summary>
        /// Fn REM on real operands: <c>q</c> is the TRUNCATED integer part
        /// (002076B EX,INT) written to operand 3, and the remainder lands in
        /// the FLOAT register named by the opcode's low bits (002101B
        /// <c>ORD TYP,F ... SINGLE XRES EX,DIFF</c>).
        /// </summary>
        /// <remarks>RED until the fix: today the remainder goes to I&lt;n&gt;.</remarks>
        [Test]
        public void Micro_FRem_HostMath_RemainderInFloatRegister()
        {
            CheckFRem(0x58, 1, 7.5, 2.0, 3.0, 1.5);         // truncates 3.75 -> 3
            CheckFRem(0x58, 1, -7.5, 2.0, -3.0, -1.5);      // toward zero, not floor
            CheckFRem(0x59, 2, 10.0, 4.0, 2.0, 2.0);        // F2: the register field
            CheckFRem(0x58, 1, 1.0, 3.0, 0.0, 1.0);         // q = 0 (the 002067B/002070B arm)
        }

        private static void CheckFRem(byte op2, int n, double x, double y, double truthQ, double truthR)
        {
            byte[] code = new byte[17];
            code[0] = 0xFE;
            code[1] = op2;
            PutAbs(code, 2, CellX);
            PutAbs(code, 7, CellY);
            PutAbs(code, 12, CellQ);
            var mem = new[]
            {
                new OracleRunner.MemCell(CellX, 4, F(x)),
                new OracleRunner.MemCell(CellY, 4, F(y)),
                new OracleRunner.MemCell(CellQ, 4, 0xDEADBEEF),
            };
            var check = new[] { new OracleRunner.MemCell(CellQ, 4, 0u) };
            OracleState seed = Seed();
            seed.X[n - 1] = 0x1234ABCD;                     // the integer register must survive
            OracleState final = OracleRunner.RunMicroOnly(code, seed, mem, check, out uint[] vals);
            Assert.Multiple(() =>
            {
                Close(Float500.ToDouble(vals[0]), truthQ, $"F REM <q> of {x}/{y}");
                Close(Float500.ToDouble(final.A[n - 1]), truthR, $"F{n} REM remainder of {x}/{y}");
                Assert.That(final.X[n - 1], Is.EqualTo(0x1234ABCDu), $"I{n} untouched by the F-typed ORD");
                Assert.That(final.P, Is.EqualTo(OracleRunner.Program + 17), "P past the instruction");
            });
        }

        /// <summary>
        /// Dn REM (177134B): the D twin. Also the first exercise of the
        /// <c>RegisterFieldDest | DoublePair</c> combination G3 flagged - the
        /// x and y pairs each arrive as a most-ORB plus a SECOND ORB
        /// (000247B+002102B, 002103B+002104B), and <c>q</c> is written in two
        /// halves at DIFFERENT latches: most at EA2 (002121B), least at EA1+4
        /// (002122B). Asserting both q words is what measures that.
        /// </summary>
        /// <remarks>RED until the fix: 002124B is a PAIR ORD, and
        /// WriteRegisterDPairCore has no register-field route, so the
        /// remainder is dropped entirely today.</remarks>
        [Test]
        public void Micro_DRem_HostMath_RemainderPair()
        {
            CheckDRem(0x5C, 1, 7.5, 2.0, 3.0, 1.5);
            CheckDRem(0x5C, 1, -100.25, 3.0, -33.0, -1.25);
            CheckDRem(0x5D, 2, 1e6 + 0.5, 1000.0, 1000.0, 0.5);
        }

        private static void CheckDRem(byte op2, int n, double x, double y, double truthQ, double truthR)
        {
            byte[] code = new byte[17];
            code[0] = 0xFE;
            code[1] = op2;
            PutAbs(code, 2, CellX);
            PutAbs(code, 7, CellY);
            PutAbs(code, 12, CellQ);
            var mem = new OracleRunner.MemCell[6];
            PutPair(mem, 0, CellX, x);
            PutPair(mem, 2, CellY, y);
            mem[4] = new OracleRunner.MemCell(CellQ, 4, 0xDEADBEEF);
            mem[5] = new OracleRunner.MemCell(CellQ + 4, 4, 0xDEADBEEF);
            var check = new[]
            {
                new OracleRunner.MemCell(CellQ, 4, 0u),
                new OracleRunner.MemCell(CellQ + 4, 4, 0u),
            };
            OracleState seed = Seed();
            seed.X[n - 1] = 0x1234ABCD;
            OracleState final = OracleRunner.RunMicroOnly(code, seed, mem, check, out uint[] vals);
            Assert.Multiple(() =>
            {
                CloseD(Float500.PairToDouble(vals[0], vals[1]), truthQ, $"D REM <q> of {x}/{y}");
                CloseD(GetD(final, n), truthR, $"D{n} REM remainder of {x}/{y}");
                Assert.That(final.X[n - 1], Is.EqualTo(0x1234ABCDu), $"I{n} untouched");
            });
        }

        // ==================================================================
        // 3. ARITHMETIC__div_ - VERDICT 3. All 68 new divergences are `Dn /`
        // (000067B -> 000070B), and every measured one is a divide by zero
        // the functional Divide.cs declares it does not model for D:
        // "only F is saturated here; D keeps the pre-existing trap-unchanged
        // behaviour for now".
        // ==================================================================

        /// <summary>
        /// The corpus's `D1 / b.0` shape: 1.0 divided by an all-zero pair.
        /// 001304B `C,ALU T,FZRO F,ORCA A,BM#37 B,AM#20 D,AM#30` (false arm -
        /// the dividend is not zero) builds 0x7FFFFFFF, 001305B `F,FONE`
        /// builds the all-ones least half, 001306B delivers the pair and jumps
        /// to 005221B for S1 bit 12. The golden leaves the register unchanged.
        /// </summary>
        [Test]
        public void Micro_DDiv_ZeroDivisor_SaturatesPair()
        {
            byte[] code = new byte[6];
            code[0] = 0xE8;                                     // D1 / (350B)
            PutAbs(code, 1, CellX);
            var mem = new[]
            {
                new OracleRunner.MemCell(CellX, 4, 0u),
                new OracleRunner.MemCell(CellX + 4, 4, 0u),
            };
            OracleState seed = Seed();
            SeedD(seed, 1, 1.0);                                // the corpus's dividend
            bool dz = false;
            OracleState final = OracleRunner.RunMicroOnly(code, seed, mem, null, out _,
                microInspect: c => dz = (c.Regs.S1 & S1DivideByZero) != 0);
            Assert.Multiple(() =>
            {
                Assert.That(final.A[0], Is.EqualTo(DzMost), "most := ~(1<<31) | Rn.most (001304B ORCA)");
                Assert.That(final.E[0], Is.EqualTo(DzLeast), "least := all ones (001305B FONE)");
                Assert.That(dz, Is.True, "DZ - 001306B `JMP 005221`");
            });
        }

        /// <summary>The other side of the same two <c>C,ALU</c> words: a ZERO
        /// dividend takes the TRUE (<c>FZRO</c>) arm on both, so 0.0/0.0 is
        /// 0.0 and is NOT saturated - the D twin of the integer rule the
        /// functional Divide.cs measured on the B30 ("a zero dividend is not
        /// saturated").</summary>
        [Test]
        public void Micro_DDiv_ZeroDividend_ZeroDivisor_StaysZero()
        {
            byte[] code = new byte[6];
            code[0] = 0xE8;
            PutAbs(code, 1, CellX);
            var mem = new[]
            {
                new OracleRunner.MemCell(CellX, 4, 0u),
                new OracleRunner.MemCell(CellX + 4, 4, 0u),
            };
            OracleState seed = Seed();                          // D1 = 0.0
            bool dz = false;
            OracleState final = OracleRunner.RunMicroOnly(code, seed, mem, null, out _,
                microInspect: c => dz = (c.Regs.S1 & S1DivideByZero) != 0);
            Assert.Multiple(() =>
            {
                Assert.That(final.A[0], Is.EqualTo(0u), "0.0 / 0.0 -> 0.0 most (001304B TRUE arm FZRO)");
                Assert.That(final.E[0], Is.EqualTo(0u), "least stays zero (001305B TRUE arm FZRO)");
                Assert.That(dz, Is.True, "DZ still raised");
            });
        }

        /// <summary>
        /// THE REGISTER FIELD. `Dn /` is the two-operand form, so the DIVIDEND
        /// is the register pair itself, delivered by the <c>ORA</c> on 000070B
        /// (<c>ALU,ADIR A,A#0/A,AM#0 D,AM#20 ORA ORB TYP,F ... DOUBLE
        /// EX,ARMULA</c>): ORA ORs the opcode's register number into the A
        /// select, so the A side is AM#n:AL#n, not AM#0:AL#0.
        /// <para>Every G3/A1 D-divide case before this one used D1, where the
        /// raw A select is right BY ACCIDENT. n = 2, 3, 4 is the measurement
        /// that separates the two readings - and it is how the corpus's 24
        /// real-divisor D2/D3/D4 divergences were found.</para>
        /// </summary>
        /// <remarks>RED until <c>CpuND500UC.ExecuteExternalOp</c>'s
        /// <c>case 0x16</c> (EX,ARMULA, ExUnit == 1) gains the <c>w.OrA</c>
        /// A-side arm its SUM/DIFF/MUL/MULA neighbours already carry - see §4.3
        /// of the report. Today the A side is <c>TryReadDoublePairA</c> on the
        /// RAW select, so the dividend read is always pair 1.</remarks>
        [Test]
        public void Micro_DDiv_DividendIsTheOpcodesRegisterPair()
        {
            CheckDDiv(0xE9, 2, 10.5, 2.0, 5.25);            // D2 / [2.0]
            CheckDDiv(0xEA, 3, -9.0, 4.0, -2.25);           // D3 / [4.0]
            CheckDDiv(0xEB, 4, 1e6, 1000.0, 1000.0);        // D4 / [1000.0]
            CheckDDiv(0xE8, 1, 10.5, 2.0, 5.25);            // D1 - the accidental pass, kept as the control
        }

        private static void CheckDDiv(byte op, int n, double x, double y, double truth)
        {
            byte[] code = new byte[6];
            code[0] = op;
            PutAbs(code, 1, CellX);
            var mem = new OracleRunner.MemCell[2];
            PutPair(mem, 0, CellX, y);
            OracleState seed = Seed();
            SeedD(seed, n, x);
            // D1 is left at 0.0 on purpose for n != 1: if the A side reads the
            // raw AM#0:AL#0 select instead of the ORA'd pair, the dividend is
            // this zero and the result comes back 0.0 with Z set - which is
            // exactly the corpus diff `a2=2AD40000!=00000000 ... Z=0!=1`.
            OracleState final = OracleRunner.RunMicroOnly(code, seed, mem, null, out _);
            Assert.Multiple(() =>
            {
                CloseD(GetD(final, n), truth, $"D{n} / [{y}]");
                Assert.That(final.Zro, Is.EqualTo(0), "a non-zero quotient leaves Z clear");
                Assert.That(final.P, Is.EqualTo(OracleRunner.Program + 6), "P past the instruction");
            });
        }

        /// <summary>The divide-by-zero saturation with a register field that is
        /// not 1: the same 001304B/001305B pattern must land in D3, and D1 must
        /// not be read as the dividend nor written as the destination.</summary>
        /// <remarks>RED until the same EX,ARMULA fix: today the A side reads
        /// D1 = 0.0, takes the zero-dividend arm and delivers 0 instead of the
        /// saturation.</remarks>
        [Test]
        public void Micro_DDiv_ZeroDivisor_SaturatesTheOpcodesRegister()
        {
            byte[] code = new byte[6];
            code[0] = 0xEA;                                     // D3 /
            PutAbs(code, 1, CellX);
            var mem = new[]
            {
                new OracleRunner.MemCell(CellX, 4, 0u),
                new OracleRunner.MemCell(CellX + 4, 4, 0u),
            };
            OracleState seed = Seed();
            SeedD(seed, 3, 1.0);                                // D1 deliberately left 0.0
            bool dz = false;
            OracleState final = OracleRunner.RunMicroOnly(code, seed, mem, null, out _,
                microInspect: c => dz = (c.Regs.S1 & S1DivideByZero) != 0);
            Assert.Multiple(() =>
            {
                Assert.That(final.A[2], Is.EqualTo(DzMost), "D3 most := the DZ saturation");
                Assert.That(final.E[2], Is.EqualTo(DzLeast), "D3 least := all ones");
                Assert.That(final.A[0], Is.EqualTo(0u), "D1 must not be written");
                Assert.That(dz, Is.True, "DZ raised");
            });
        }

        /// <summary>
        /// The corpus's `D1 / b.1` shape and the second golden fault: a divisor
        /// whose BITS are non-zero (0x00000001_00000000) but whose ND exponent
        /// field is 0. Exponent 0 means exactly zero, so the hardware's
        /// <c>SET COND,MDZ</c> takes the same divide-by-zero arm. The
        /// functional tests the raw 64 bits, misses it, divides by host 0.0 and
        /// records +Inf as result 0 with Z = 1 and O = 1.
        /// </summary>
        [Test]
        public void Micro_DDiv_ExponentZeroDivisor_IsDivideByZero()
        {
            byte[] code = new byte[6];
            code[0] = 0xE8;
            PutAbs(code, 1, CellX);
            var mem = new[]
            {
                new OracleRunner.MemCell(CellX, 4, 0x00000001u),    // exponent field (bits 30-22) = 0
                new OracleRunner.MemCell(CellX + 4, 4, 0u),
            };
            OracleState seed = Seed();
            SeedD(seed, 1, 1.0);
            bool dz = false;
            OracleState final = OracleRunner.RunMicroOnly(code, seed, mem, null, out _,
                microInspect: c => dz = (c.Regs.S1 & S1DivideByZero) != 0);
            Assert.Multiple(() =>
            {
                Assert.That(final.A[0], Is.EqualTo(DzMost), "same DZ saturation as an all-zero divisor");
                Assert.That(final.E[0], Is.EqualTo(DzLeast));
                Assert.That(dz, Is.True, "DZ - the divisor IS 0.0 in ND format");
                Assert.That(final.Zro, Is.EqualTo(0), "golden says Z=1 from its +Inf path; the saturated pair is not zero");
                Assert.That(final.Ovfl, Is.EqualTo(0), "golden says O=1 from the same path; no word on the DZ arm sets O");
            });
        }
    }
}
