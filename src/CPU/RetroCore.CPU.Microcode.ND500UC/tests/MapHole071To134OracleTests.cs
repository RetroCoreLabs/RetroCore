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
    /// MILESTONE 17 - the rest of the 000071B-000134B dispatch-entry hole,
    /// carved and executed: SUB2/MUL2/DIV2 (ch.11.6-11.8, dest = operand 1),
    /// the F ADD2 twin (000072B), MUL4/DIV4 (ch.11.13/11.14 - product low /
    /// quotient to operand 3, OVERFLOW / REMAINDER to Rn) and UMUL (ch.11.15,
    /// the unsigned EX,UMUL pair collect). Differential oracle vs the
    /// functional CpuND500 plus micro-only pins for the classic DZ clamp arms
    /// (the functional hard-traps there - the UDIV/DIV3 generation split) and
    /// host-math for the D 2-operand twins (the functional D drops 2 mantissa
    /// bits by design and is not a valid oracle - survey §1.6).
    /// </summary>
    /// <remarks>
    /// <para><b>Entry pairing evidence</b> (see the DispatchMap500 milestone-17
    /// comment block): manual catalog order 11.5-11.16 laid over the entry
    /// region; DIV2's int triple pinned BY/H/W by the DZ-clamp widths 001226B
    /// (BM#7) / 001230B (BM#17) / 001232B (LARG 77777,177777) - the same
    /// evidence shape that pinned DIV3; MUL4 by the explicit TYP,BY/TYP,HW
    /// entry words and the EXFUNC=12 overflow shifts -8/-16 (001337B arg
    /// 177770B, 001343B arg 177760B); UMUL by the EX,UMUL ("F,XOR" = EXFUNC
    /// 31B) twin of MUL4-W's EX,MUL pair collect; DIV4 by the UDIV remainder
    /// tail (001374B EX,MUL + 001375B `ALU,A-B-1 ... ORD JMPMAP`) with SIGNED
    /// EX,CTF staging (001364B/001365B).</para>
    /// <para><b>Known functional-CPU discrepancy family</b> (NOT fixed there -
    /// the microcode is the authority): the ADD2-family unsigned bit-31 carry
    /// (milestone-12 probe). The 2-operand corpus below picks operands off
    /// that edge; the probe lives with the milestone-12 tests.</para>
    /// </remarks>
    [TestFixture]
    public sealed class MapHole071To134OracleTests
    {
        private const uint Field = 0x6100;              // memory cell (operand 1 / a)
        private const uint Dest = 0x6200;               // memory destination cell

        private static uint F(double v) => Float500.FromDouble(v, out _, out _);

        // ------------------------------------------------------------------
        // SUB2 (entries 000074B-000076B) - `<a> - <b> -> <a>`.
        // ------------------------------------------------------------------

        /// <summary>SUB2 vs the functional CpuND500: W/BY/H widths, memory and
        /// register destinations, the F twin (000075B EX,DIFF).</summary>
        [Test]
        public void Oracle_Sub2()
        {
            var tally = new OracleRunner.Tally("sub2");

            // W sub2 W1, W2: 1000 - 8 (register dest - the 001162B ORD arm).
            {
                OracleState seed = new OracleState();
                seed.X[0] = 1000;
                seed.X[1] = 8;
                byte[] code = { 0xE0, 0xD0, 0xD1 };
                tally.Count("W sub2 reg 1000-8", OracleRunner.RunBoth(code, seed));
            }
            // W sub2 mem, $5: memory RMW at the operand-1 EA (PASSAA AA,EA1).
            {
                OracleState seed = new OracleState();
                byte[] code = { 0xE0, 0xC4, 0x00, 0x00, 0x61, 0x00, 0x05 };
                var memSeed = new[] { new OracleRunner.MemCell(Field, 4, 0x00030000) };
                var memCheck = new[] { new OracleRunner.MemCell(Field, 4, 0) };
                tally.Count("W sub2 mem-5", OracleRunner.RunBoth(code, seed, memSeed, memCheck));
            }
            // BY sub2 BY1, BY2 with byte wrap (0x10 - 0x20).
            {
                OracleState seed = new OracleState();
                seed.X[0] = 0x10;
                seed.X[1] = 0x20;
                byte[] code = { 0xFC, 0x58, 0xD0, 0xD1 };
                tally.Count("BY sub2 wrap", OracleRunner.RunBoth(code, seed));
            }
            // H sub2 mem:H, H1.
            {
                OracleState seed = new OracleState();
                seed.X[0] = 0x123;
                byte[] code = { 0xFC, 0x59, 0xC4, 0x00, 0x00, 0x61, 0x00, 0xD0 };
                var memSeed = new[] { new OracleRunner.MemCell(Field, 2, 0x4321) };
                var memCheck = new[] { new OracleRunner.MemCell(Field, 2, 0) };
                tally.Count("H sub2 mem-reg", OracleRunner.RunBoth(code, seed, memSeed, memCheck));
            }
            // W sub2: equal operands -> Z.
            {
                OracleState seed = new OracleState();
                seed.X[0] = 77;
                seed.X[1] = 77;
                byte[] code = { 0xE0, 0xD0, 0xD1 };
                tally.Count("W sub2 Z", OracleRunner.RunBoth(code, seed));
            }
            // F sub2 A1, A2: 100.0 - 8.5 (the 000075B EX,DIFF twin, collect
            // 001110B).
            {
                OracleState seed = new OracleState();
                seed.A[0] = F(100.0);
                seed.A[1] = F(8.5);
                byte[] code = { 0xFC, 0x5B, 0xD0, 0xD1 };
                tally.Count("F sub2 100-8.5", OracleRunner.RunBoth(code, seed));
            }
            // F sub2 mem, A1: memory float RMW.
            {
                OracleState seed = new OracleState();
                seed.A[0] = F(2.5);
                byte[] code = { 0xFC, 0x5B, 0xC4, 0x00, 0x00, 0x61, 0x00, 0xD0 };
                var memSeed = new[] { new OracleRunner.MemCell(Field, 4, F(-37.5)) };
                var memCheck = new[] { new OracleRunner.MemCell(Field, 4, 0) };
                tally.Count("F sub2 mem-2.5", OracleRunner.RunBoth(code, seed, memSeed, memCheck));
            }
            tally.AssertAndPrint();
        }

        // ------------------------------------------------------------------
        // MUL2 (entries 000077B-000100B) - `<a> * <b> -> <a>`.
        // ------------------------------------------------------------------

        /// <summary>MUL2 vs the functional CpuND500 (int via the 001174B/
        /// 001175B EX,MUL + 001100B collect; F via 001176B -> 001110B).</summary>
        [Test]
        public void Oracle_Mul2()
        {
            var tally = new OracleRunner.Tally("mul2");

            // W mul2 W1, W2: 123 * 45.
            {
                OracleState seed = new OracleState();
                seed.X[0] = 123;
                seed.X[1] = 45;
                byte[] code = { 0xFC, 0x5F, 0xD0, 0xD1 };
                tally.Count("W mul2 123*45", OracleRunner.RunBoth(code, seed));
            }
            // W mul2 mem, $3: memory RMW.
            {
                OracleState seed = new OracleState();
                byte[] code = { 0xFC, 0x5F, 0xC4, 0x00, 0x00, 0x61, 0x00, 0x03 };
                var memSeed = new[] { new OracleRunner.MemCell(Field, 4, 0x00300021) };
                var memCheck = new[] { new OracleRunner.MemCell(Field, 4, 0) };
                tally.Count("W mul2 mem*3", OracleRunner.RunBoth(code, seed, memSeed, memCheck));
            }
            // BY mul2 with negative: -3 * 5 (byte).
            {
                OracleState seed = new OracleState();
                seed.X[0] = 0xFD;                       // -3 as a byte
                seed.X[1] = 5;
                byte[] code = { 0xFC, 0x5D, 0xD0, 0xD1 };
                tally.Count("BY mul2 -3*5", OracleRunner.RunBoth(code, seed));
            }
            // H mul2 H1, H2: 250 * 40.
            {
                OracleState seed = new OracleState();
                seed.X[0] = 250;
                seed.X[1] = 40;
                byte[] code = { 0xFC, 0x5E, 0xD0, 0xD1 };
                tally.Count("H mul2 250*40", OracleRunner.RunBoth(code, seed));
            }
            // F mul2 A1, A2: 2.5 * 4.0.
            {
                OracleState seed = new OracleState();
                seed.A[0] = F(2.5);
                seed.A[1] = F(4.0);
                byte[] code = { 0xFC, 0x60, 0xD0, 0xD1 };
                tally.Count("F mul2 2.5*4", OracleRunner.RunBoth(code, seed));
            }
            tally.AssertAndPrint();
        }

        // ------------------------------------------------------------------
        // DIV2 (entries 000102B-000105B) - `<a> / <b> -> <a>` SIGNED.
        // ------------------------------------------------------------------

        /// <summary>DIV2 vs the functional CpuND500: the BY/H/W triple (per-
        /// width entries by the DZ-clamp evidence) and the F body 001265B.</summary>
        [Test]
        public void Oracle_Div2()
        {
            var tally = new OracleRunner.Tally("div2");

            // W div2 W1, W2: 1000 / -8 = -125.
            {
                OracleState seed = new OracleState();
                seed.X[0] = 1000;
                seed.X[1] = unchecked((uint)-8);
                byte[] code = { 0xFC, 0x64, 0xD0, 0xD1 };
                tally.Count("W div2 1000/-8", OracleRunner.RunBoth(code, seed));
            }
            // W div2 mem, $3: memory RMW dest.
            {
                OracleState seed = new OracleState();
                byte[] code = { 0xFC, 0x64, 0xC4, 0x00, 0x00, 0x61, 0x00, 0x03 };
                var memSeed = new[] { new OracleRunner.MemCell(Field, 4, 0x00300021) };
                var memCheck = new[] { new OracleRunner.MemCell(Field, 4, 0) };
                tally.Count("W div2 mem/3", OracleRunner.RunBoth(code, seed, memSeed, memCheck));
            }
            // BY div2 BY1, BY2: -100 / 7 = -14.
            {
                OracleState seed = new OracleState();
                seed.X[0] = 0x9C;                       // -100 as a byte
                seed.X[1] = 7;
                byte[] code = { 0xFC, 0x62, 0xD0, 0xD1 };
                tally.Count("BY div2 -100/7", OracleRunner.RunBoth(code, seed));
            }
            // H div2 H1, H2: 30000 / 3.
            {
                OracleState seed = new OracleState();
                seed.X[0] = 30000;
                seed.X[1] = 3;
                byte[] code = { 0xFC, 0x63, 0xD0, 0xD1 };
                tally.Count("H div2 30000/3", OracleRunner.RunBoth(code, seed));
            }
            // W div2: 5 / 9 = 0 (Z).
            {
                OracleState seed = new OracleState();
                seed.X[0] = 5;
                seed.X[1] = 9;
                byte[] code = { 0xFC, 0x64, 0xD0, 0xD1 };
                tally.Count("W div2 5/9 (Z)", OracleRunner.RunBoth(code, seed));
            }
            // F div2 A1, A2: 100.0 / 8.0 = 12.5 (000105B, ARMULA single).
            {
                OracleState seed = new OracleState();
                seed.A[0] = F(100.0);
                seed.A[1] = F(8.0);
                byte[] code = { 0xFC, 0x65, 0xD0, 0xD1 };
                tally.Count("F div2 100/8", OracleRunner.RunBoth(code, seed));
            }
            // F div2 mem, A1: -37.5 / 2.5 = -15.0 (the 001270B EA1 write-back).
            {
                OracleState seed = new OracleState();
                seed.A[0] = F(2.5);
                byte[] code = { 0xFC, 0x65, 0xC4, 0x00, 0x00, 0x61, 0x00, 0xD0 };
                var memSeed = new[] { new OracleRunner.MemCell(Field, 4, F(-37.5)) };
                var memCheck = new[] { new OracleRunner.MemCell(Field, 4, 0) };
                tally.Count("F div2 mem/2.5", OracleRunner.RunBoth(code, seed, memSeed, memCheck));
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// The classic W DIV2 divide-by-zero arm, micro-only (the functional
        /// hard-traps - the DIV3/UDIV generation split): dest := the signed
        /// max pattern via the 001232B W clamp (LARG 77777,177777 sign-folded
        /// at 001233B/001234B), S1 bit 14B via 005221B.
        /// </summary>
        [Test]
        public void Div2_DivideByZero_ClassicClamp_Pin()
        {
            OracleState seed = new OracleState();
            seed.X[0] = 1234;
            seed.X[1] = 0;
            byte[] code = { 0xFC, 0x64, 0xD0, 0xD1 };   // W div2 W1, W2
            uint s1 = 0;
            OracleState final = OracleRunner.RunMicroOnly(code, seed, null, null,
                out _, microInspect: c => s1 = c.Regs.S1);
            Assert.That(final.X[0], Is.EqualTo(0x7FFFFFFFu), "DZ dest = signed max (positive dividend)");
            Assert.That((s1 >> 12) & 1, Is.EqualTo(1u), "S1 bit 14B = the DZ trap condition (005221B)");
        }

        // ------------------------------------------------------------------
        // MUL4 / DIV4 / UMUL (entries 000125B-000133B) - the 3-operand
        // product/quotient family with the Rn overflow/remainder register.
        // ------------------------------------------------------------------

        /// <summary>MUL4 vs the functional CpuND500: product low to operand 3,
        /// overflow part to Rn (the two-ORD RegisterFieldDest shape).</summary>
        [Test]
        public void Oracle_Mul4()
        {
            var tally = new OracleRunner.Tally("mul4");

            // W1 mul4 W2, W3, W4: 0x10001 * 0x10 - product 0x100010, no
            // overflow part (W1 := 0).
            {
                OracleState seed = new OracleState();
                seed.X[1] = 0x10001;
                seed.X[2] = 0x10;
                byte[] code = { 0xFC, 0x28, 0xD1, 0xD2, 0xD3 };
                tally.Count("W mul4 small", OracleRunner.RunBoth(code, seed));
            }
            // W2 mul4 W1, W3, mem: 0x40000000 * 4 = 0x1_0000_0000 - overflow
            // part 1 -> W2, low 0 -> memory.
            {
                OracleState seed = new OracleState();
                seed.X[0] = 0x40000000;
                seed.X[2] = 4;
                byte[] code = { 0xFC, 0x29, 0xD0, 0xD2, 0xC4, 0x00, 0x00, 0x62, 0x00 };
                var memCheck = new[] { new OracleRunner.MemCell(Dest, 4, 0) };
                tally.Count("W mul4 overflow->Rn", OracleRunner.RunBoth(code, seed, null, memCheck));
            }
            // BY1 mul4 BY2, BY3, BY4: 0x30 * 0x20 = 0x600 - low byte 0x00 ->
            // BY4, overflow byte 0x06 -> BY1 (the 001337B shift -8).
            {
                OracleState seed = new OracleState();
                seed.X[1] = 0x30;
                seed.X[2] = 0x20;
                byte[] code = { 0xFC, 0x20, 0xD1, 0xD2, 0xD3 };
                tally.Count("BY mul4 0x30*0x20", OracleRunner.RunBoth(code, seed));
            }
            // H2 mul4 H1, H3, H4: 0x1234 * 0x100 (the 001343B shift -16).
            {
                OracleState seed = new OracleState();
                seed.X[0] = 0x1234;
                seed.X[2] = 0x100;
                byte[] code = { 0xFC, 0x25, 0xD0, 0xD2, 0xD3 };
                tally.Count("H mul4 0x1234*0x100", OracleRunner.RunBoth(code, seed));
            }
            tally.AssertAndPrint();
        }

        /// <summary>DIV4 vs the functional CpuND500: quotient to operand 3,
        /// remainder to Rn (ADA/truncated - both sides truncate toward 0).</summary>
        [Test]
        public void Oracle_Div4()
        {
            var tally = new OracleRunner.Tally("div4");

            // W1 div4 W2, W3, W4: 100 / 7 -> W4 = 14, W1 = 2.
            {
                OracleState seed = new OracleState();
                seed.X[1] = 100;
                seed.X[2] = 7;
                byte[] code = { 0xFC, 0x7C, 0xD1, 0xD2, 0xD3 };
                tally.Count("W div4 100/7", OracleRunner.RunBoth(code, seed));
            }
            // W2 div4 W1, W3, mem: -100 / 7 -> quotient -14, remainder -2
            // (truncated toward zero on both sides).
            {
                OracleState seed = new OracleState();
                seed.X[0] = unchecked((uint)-100);
                seed.X[2] = 7;
                byte[] code = { 0xFC, 0x7D, 0xD0, 0xD2, 0xC4, 0x00, 0x00, 0x62, 0x00 };
                var memCheck = new[] { new OracleRunner.MemCell(Dest, 4, 0) };
                tally.Count("W div4 -100/7->mem", OracleRunner.RunBoth(code, seed, null, memCheck));
            }
            // BY1 div4 BY2, BY3, BY4: 100 / -7 (byte) -> -14 r 2.
            {
                OracleState seed = new OracleState();
                seed.X[1] = 100;
                seed.X[2] = 0xF9;                       // -7 as a byte
                byte[] code = { 0xFC, 0x2C, 0xD1, 0xD2, 0xD3 };
                tally.Count("BY div4 100/-7", OracleRunner.RunBoth(code, seed));
            }
            // H1 div4 H2, H3, H4: 30001 / 3 -> 10000 r 1.
            {
                OracleState seed = new OracleState();
                seed.X[1] = 30001;
                seed.X[2] = 3;
                byte[] code = { 0xFC, 0x30, 0xD1, 0xD2, 0xD3 };
                tally.Count("H div4 30001/3", OracleRunner.RunBoth(code, seed));
            }
            // W1 div4: 3 / 10 -> quotient 0 (Z), remainder 3.
            {
                OracleState seed = new OracleState();
                seed.X[1] = 3;
                seed.X[2] = 10;
                byte[] code = { 0xFC, 0x7C, 0xD1, 0xD2, 0xD3 };
                tally.Count("W div4 3/10 (Z)", OracleRunner.RunBoth(code, seed));
            }
            tally.AssertAndPrint();
        }

        /// <summary>UMUL vs the functional CpuND500 (Umul.cs - ch.11.15,
        /// UNSIGNED product, overflow part to Rn).</summary>
        [Test]
        public void Oracle_Umul()
        {
            var tally = new OracleRunner.Tally("umul");

            // W1 umul W2, W3, W4: 0x80000000 * 2 = 0x1_0000_0000 UNSIGNED -
            // low 0, overflow 1 (a signed multiply would sign-fold).
            {
                OracleState seed = new OracleState();
                seed.X[1] = 0x80000000;
                seed.X[2] = 2;
                byte[] code = { 0xFC, 0x80, 0xD1, 0xD2, 0xD3 };
                tally.Count("umul 0x80000000*2", OracleRunner.RunBoth(code, seed));
            }
            // W2 umul W1, W3, W4: 0xFFFFFFFF * 0xFFFFFFFF = low 1, overflow
            // 0xFFFFFFFE - the full unsigned range.
            {
                OracleState seed = new OracleState();
                seed.X[0] = 0xFFFFFFFF;
                seed.X[2] = 0xFFFFFFFF;
                byte[] code = { 0xFC, 0x81, 0xD0, 0xD2, 0xD3 };
                tally.Count("umul max*max", OracleRunner.RunBoth(code, seed));
            }
            // W1 umul W2, $5, mem: small product, no overflow.
            {
                OracleState seed = new OracleState();
                seed.X[1] = 12345;
                byte[] code = { 0xFC, 0x80, 0xD1, 0x05, 0xC4, 0x00, 0x00, 0x62, 0x00 };
                var memCheck = new[] { new OracleRunner.MemCell(Dest, 4, 0) };
                tally.Count("umul 12345*5->mem", OracleRunner.RunBoth(code, seed, null, memCheck));
            }
            tally.AssertAndPrint();
        }

        // ------------------------------------------------------------------
        // The D 2-operand twins (000073B/000076B/000101B/000106B) - host-math
        // only (the functional D unit drops 2 mantissa bits by design).
        // ------------------------------------------------------------------

        /// <summary>D ADD2/SUB2/MUL2/DIV2 - the host-math axis, memory-pair
        /// destination = operand 1 (the DoublePair + DestFirstOperand shape;
        /// the 001106B/001107B most/least collect writes at EA1/EA1+4).</summary>
        [Test]
        public void Double2Op_HostMath()
        {
            CheckD2Op(0x57, 41.25, -2.125, 41.25 + -2.125);     // D add2 (176127B -> 073B)
            CheckD2Op(0x5C, 41.25, -2.125, 41.25 - -2.125);     // D sub2 (176134B -> 076B)
            CheckD2Op(0x61, 12.5, -3.0, 12.5 * -3.0);           // D mul2 (176141B -> 101B)
            CheckD2Op(0x66, 123.456, -0.875, 123.456 / -0.875); // D div2 (176146B -> 106B)
        }

        private static void CheckD2Op(byte op2, double a, double b, double truth)
        {
            Float500.PairFromDouble(a, out uint am, out uint al, out _, out _);
            Float500.PairFromDouble(b, out uint bm, out uint bl, out _, out _);
            byte[] code = { 0xFC, op2,
                0xC4, 0x00, 0x00, 0x61, 0x00,                   // op1 = [0x6100] (D pair, THE DEST)
                0xC4, 0x00, 0x00, 0x61, 0x10 };                 // op2 = [0x6110] (D pair)
            var memSeed = new[]
            {
                new OracleRunner.MemCell(Field, 4, am),  new OracleRunner.MemCell(Field + 4, 4, al),
                new OracleRunner.MemCell(0x6110, 4, bm), new OracleRunner.MemCell(0x6114, 4, bl),
            };
            var memCheck = new[]
            {
                new OracleRunner.MemCell(Field, 4, 0), new OracleRunner.MemCell(Field + 4, 4, 0),
            };
            OracleRunner.RunMicroOnly(code, new OracleState(), memSeed, memCheck, out uint[] vals);
            double got = Float500.PairToDouble(vals[0], vals[1]);
            Assert.That(Math.Abs(got - truth) / Math.Abs(truth), Is.LessThan(1e-13),
                $"D 2-op 0x{op2:X2}: truth {truth}, got {got}");
        }
    }
}
