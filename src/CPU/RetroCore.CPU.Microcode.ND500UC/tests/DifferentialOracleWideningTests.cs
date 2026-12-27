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
    /// MILESTONE 3c: the WIDENED differential-oracle corpus - every instruction
    /// family added to <see cref="DispatchMap500"/> in 3c, run through BOTH the
    /// microword <see cref="CpuND500UC"/> (real CONT-STORE-10611 microcode,
    /// under test) and the functional CpuND500 (answer key), asserting ZERO
    /// DIVERGE per family (see <see cref="OracleRunner"/> and the 3b fixture
    /// <see cref="DifferentialOracleTests"/> for the conventions).
    /// </summary>
    /// <remarks>
    /// <para><b>New engine plumbing exercised here</b> (all cited in the src
    /// comments): BY/H register destinations zero-fill (§7.4), TYP,F plain-ALU
    /// register destination (Fn CLR), CRY,STAT main-status carry-in
    /// (ADDC/SUBC/INVC), ST,SAVAC compare status (S = sign XOR overflow, O
    /// reset - COMP/TEST), and the OperandDest shape (STZ/SET1/INCR/DECR).</para>
    /// <para><b>Seeding convention</b> (same as 3b): families whose functional
    /// implementation PRESERVES C and/or O where the microcode's status save
    /// RESETS them seed those bits 0 - the known functional-CPU discrepancy is
    /// pinned separately (3b StatusClear probe + the 3c O-reset probe below),
    /// never hidden. Arithmetic families that overwrite all four flags on both
    /// sides seed the flags freely.</para>
    /// </remarks>
    [TestFixture]
    public class DifferentialOracleWideningTests
    {
        private const uint Prog = OracleRunner.Program;     // 0x5000
        private const uint LocalBase = 0x6000;              // B register / local data area
        private const uint RecordBase = 0x6800;             // R register / record data area

        /// <summary>Fresh seed with sentinel values in every untouched register
        /// (same shape as the 3b fixture's).</summary>
        private static OracleState Seed()
        {
            OracleState s = new OracleState
            {
                L = 0x00051111,
                B = LocalBase,
                R = RecordBase,
            };
            s.X[0] = 0x01010101;
            s.X[1] = 0x02020202;
            s.X[2] = 0x03030303;
            s.X[3] = 0x04040404;
            for (int i = 0; i < 4; i++)
            {
                s.A[i] = 0xA0A0A000u + (uint)i;
                s.E[i] = 0xE0E0E000u + (uint)i;
            }
            return s;
        }

        private static void RunCase(OracleRunner.Tally tally, string name, byte[] code,
            OracleState seed, MemCell[]? memSeed = null, MemCell[]? memCheck = null)
        {
            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memSeed, memCheck);
            tally.Count(name, r);
        }

        // Value pairs exercising width edges for BY (8-bit) and H (16-bit) ops.
        private static readonly uint[] ByteValues = { 0x00, 0x01, 0x7F, 0x80, 0xFF, 0x55 };
        private static readonly uint[] HalfValues = { 0x0000, 0x0001, 0x7FFF, 0x8000, 0xFFFF, 0x1234 };

        /// <summary>BY/H register LOAD (`BYn := / Hn :=`, entry 000002B - the
        /// §7.4 zero-fill pin: the upper register part must clear). C/O seeded 0
        /// (functional SetStatusZS preserves them - the 3b discrepancy).</summary>
        [Test]
        public void Oracle_ByH_Load()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("BY/H := load");
            for (int i = 0; i < ByteValues.Length; i++)
            {
                // BY1 := W2 (register operand, byte width, zero-fill W1's upper 24).
                OracleState s = Seed();
                s.X[1] = 0xDDCCBB00u | ByteValues[i];
                RunCase(tally, $"BY1:=W2 {ByteValues[i]:X2}", new byte[] { 0x04, 0xD1 }, s);

                // H3 := memory (halfword read).
                OracleState sm = Seed();
                RunCase(tally, $"H3:=local:B {HalfValues[i]:X4}", new byte[] { 0x0A, 0xC1, 0x14 }, sm,
                    new MemCell[] { new MemCell(LocalBase + 0x14, 2, HalfValues[i]) });

                // BY2 := memory (byte read).
                OracleState sb = Seed();
                RunCase(tally, $"BY2:=local:B {ByteValues[i]:X2}", new byte[] { 0x05, 0xC1, 0x14 }, sb,
                    new MemCell[] { new MemCell(LocalBase + 0x14, 1, ByteValues[i]) });
            }
            // Constants: :B into a BY load passes as-is (no extension at BY type).
            OracleState sc = Seed();
            RunCase(tally, "BY4:=0xFF:B", new byte[] { 0x07, 0xCD, 0xFF }, sc);
            OracleState sh = Seed();
            RunCase(tally, "H1:=0x8000:H", new byte[] { 0x08, 0xCE, 0x80, 0x00 }, sh);
            tally.AssertAndPrint();
        }

        /// <summary>BY/H ADD/SUB (two-byte opcodes 176064B+/176074B+ etc., the
        /// SAME entries 000047B/000053B as W through ORT) - width-masked flags
        /// and the zero-filled register result.</summary>
        [Test]
        public void Oracle_ByH_AddSub()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("BY/H +/-");
            uint[,] byPairs =
            {
                { 0x01, 0x02 },     // plain
                { 0x7F, 0x01 },     // byte overflow to sign
                { 0xFF, 0x01 },     // byte carry + zero
                { 0x80, 0x80 },     // C + O + Z at byte width
                { 0x00, 0x00 },     // zero
            };
            // Seeds keep the UPPER register parts CLEAN (the architected state
            // after any BY/H register write - §7.4 zero-fill): the functional
            // Add/Subtract compute C/O over the FULL 32-bit register content
            // (`carry = result > 0xFF` on the unmasked sum), which matches the
            // microcode's typed-width carry only when the upper parts are zero.
            // The garbage-upper divergence is a FUNCTIONAL-CPU BUG, pinned in
            // ByHArithWidthCarry_KnownFunctionalCpuDiscrepancy_Probe below.
            for (int i = 0; i < byPairs.GetLength(0); i++)
            {
                OracleState s = Seed();
                s.X[0] = byPairs[i, 0];
                s.X[1] = byPairs[i, 1];
                RunCase(tally, $"BY1+BY2 pair{i}", new byte[] { 0xFC, 0x34, 0xD1 }, s);

                OracleState s2 = Seed();
                s2.X[0] = byPairs[i, 0] << 8;
                s2.X[1] = byPairs[i, 1] << 8;
                RunCase(tally, $"H1+H2 pair{i}", new byte[] { 0xFC, 0x38, 0xD1 }, s2);

                OracleState s3 = Seed();
                s3.X[0] = byPairs[i, 0];
                s3.X[1] = byPairs[i, 1];
                RunCase(tally, $"BY1-BY2 pair{i}", new byte[] { 0xFC, 0x3C, 0xD1 }, s3);

                OracleState s4 = Seed();
                s4.X[2] = byPairs[i, 0] << 8;
                s4.X[3] = byPairs[i, 1] << 8;
                RunCase(tally, $"H3-H4 pair{i}", new byte[] { 0xFC, 0x42, 0xD3 }, s4);
            }
            // Memory operands through the same entries.
            OracleState sm = Seed();
            sm.X[0] = 0x10;
            RunCase(tally, "BY1+mem", new byte[] { 0xFC, 0x34, 0xC1, 0x14 }, sm,
                new MemCell[] { new MemCell(LocalBase + 0x14, 1, 0xF0) });
            OracleState sm2 = Seed();
            sm2.X[1] = 0x1000;
            RunCase(tally, "H2-mem", new byte[] { 0xFC, 0x41, 0xC1, 0x14 }, sm2,
                new MemCell[] { new MemCell(LocalBase + 0x14, 2, 0x0FFF) });
            tally.AssertAndPrint();
        }

        /// <summary>BY/H logical AND/OR/XOR (176220B-176247B, shared entries
        /// 000165B/167B/171B) and BY/H INV (177024B-033B, entry 000043B).
        /// C/O seeded 0 (logic ops - SAVA clears, functional preserves).</summary>
        [Test]
        public void Oracle_ByH_Logical()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("BY/H logical");
            // opcode second byte per (op, type): AND BY=0x90 H=0x94, OR BY=0x98
            // H=0x9C, XOR BY=0xA0 H=0xA4 (all +n-1 for the register).
            byte[] ops = { 0x90, 0x94, 0x98, 0x9C, 0xA0, 0xA4 };
            for (int o = 0; o < ops.Length; o++)
            {
                OracleState s = Seed();
                s.X[0] = 0x111111F0;
                s.X[1] = 0x22222218;
                RunCase(tally, $"op FC{ops[o]:X2} reg", new byte[] { 0xFC, ops[o], 0xD1 }, s);

                OracleState sm = Seed();
                sm.X[0] = 0x333333AA;
                RunCase(tally, $"op FC{ops[o]:X2} mem", new byte[] { 0xFC, ops[o], 0xC1, 0x14 }, sm,
                    new MemCell[] { new MemCell(LocalBase + 0x14, 2, 0x0F0F) });
            }
            // BY/H INV - one's complement, register-only, zero-fill.
            uint[] invValues = { 0x00, 0xFF, 0x55, 0x80 };
            for (int i = 0; i < invValues.Length; i++)
            {
                OracleState s = Seed();
                s.X[1] = 0x99999900u | invValues[i];
                RunCase(tally, $"BY2 INV {invValues[i]:X2}", new byte[] { 0xFE, 0x15 }, s);
                OracleState s2 = Seed();
                s2.X[2] = 0x77770000u | (invValues[i] << 8);
                RunCase(tally, $"H3 INV {invValues[i] << 8:X4}", new byte[] { 0xFE, 0x1A }, s2);
            }
            tally.AssertAndPrint();
        }

        /// <summary>COMP (register/memory/constant compare, entry 000023B -
        /// ST,SAVAC: S = sign XOR overflow, C = no-borrow, O reset) for BY/W/H.
        /// O seeded 0 (the functional Comp preserves O where SAVAC resets it -
        /// same discrepancy class as 3b finding 3; C is overwritten by both
        /// sides and seeded freely).</summary>
        [Test]
        public void Oracle_Comp()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("COMP");
            uint[,] pairs =
            {
                { 5, 3 },                       // greater
                { 3, 5 },                       // less
                { 5, 5 },                       // equal
                { 0, 0 },                       // equal zero
                { 0x80000000, 1 },              // signed less via overflow (S = sign^O)
                { 0x7FFFFFFF, 0xFFFFFFFF },     // signed greater via overflow
                { 0xFFFFFFFF, 1 },              // -1 vs 1
                { 0x12345678, 0x12345678 },
            };
            for (int i = 0; i < pairs.GetLength(0); i++)
            {
                OracleState s = Seed();
                s.X[0] = pairs[i, 0];
                s.X[1] = pairs[i, 1];
                s.Cry = i & 1;                  // C is overwritten - must not leak
                RunCase(tally, $"W1 COMP W2 pair{i}", new byte[] { 0x34, 0xD1 }, s);
            }
            // BY compare: byte-width sign/overflow.
            uint[,] byPairs = { { 0x7F, 0xFF }, { 0x80, 0x01 }, { 0x10, 0x10 }, { 0x00, 0xFF } };
            for (int i = 0; i < byPairs.GetLength(0); i++)
            {
                OracleState s = Seed();
                s.X[2] = byPairs[i, 0];
                s.X[3] = byPairs[i, 1];
                RunCase(tally, $"BY3 COMP BY4 pair{i}", new byte[] { 0x32, 0xD3 }, s);
            }
            // H compare via the two-byte opcode, memory operand + constant.
            OracleState sm = Seed();
            sm.X[0] = 0x8000;
            RunCase(tally, "H1 COMP mem", new byte[] { 0xFC, 0x1C, 0xC1, 0x14 }, sm,
                new MemCell[] { new MemCell(LocalBase + 0x14, 2, 0x7FFF) });
            OracleState sc = Seed();
            sc.X[1] = 5;
            RunCase(tally, "W2 COMP 3:S", new byte[] { 0x35, 0x03 }, sc);
            tally.AssertAndPrint();
        }

        /// <summary>TEST (compare operand against zero, entry 000034B: the
        /// microcode computes (-1) + op + 1 through the init-path constant
        /// AL#37 - C is ALWAYS set, matching the functional C=(type!=BI)).</summary>
        [Test]
        public void Oracle_Test()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("TEST");
            uint[] values = { 0, 1, 0x7FFFFFFF, 0x80000000, 0xFFFFFFFF };
            for (int i = 0; i < values.Length; i++)
            {
                // W TEST of a register operand.
                OracleState s = Seed();
                s.X[1] = values[i];
                s.Cry = i & 1;                  // overwritten by both sides
                RunCase(tally, $"W TEST W2 {values[i]:X8}", new byte[] { 0x44, 0xD1 }, s);

                // W TEST of a memory operand.
                OracleState sm = Seed();
                RunCase(tally, $"W TEST mem {values[i]:X8}", new byte[] { 0x44, 0xC1, 0x14 }, sm,
                    new MemCell[] { new MemCell(LocalBase + 0x14, 4, values[i]) });
            }
            // BY/H widths.
            OracleState sb = Seed();
            RunCase(tally, "BY TEST mem 0x80", new byte[] { 0x42, 0xC1, 0x14 }, sb,
                new MemCell[] { new MemCell(LocalBase + 0x14, 1, 0x80) });
            OracleState sb0 = Seed();
            RunCase(tally, "BY TEST mem 0x00", new byte[] { 0x42, 0xC1, 0x14 }, sb0,
                new MemCell[] { new MemCell(LocalBase + 0x14, 1, 0x00) });
            OracleState sh = Seed();
            RunCase(tally, "H TEST mem 0x8000", new byte[] { 0x43, 0xC1, 0x14 }, sh,
                new MemCell[] { new MemCell(LocalBase + 0x14, 2, 0x8000) });
            tally.AssertAndPrint();
        }

        /// <summary>NEG (register negate via scratch AM#20, entries 000040B +
        /// 001142B = 0 - Rn) for BY/H/W - arithmetic, all four flags live on
        /// both sides.</summary>
        [Test]
        public void Oracle_Neg()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("NEG");
            uint[] wValues = { 0, 1, 0xFFFFFFFF, 0x80000000, 0x12345678 };
            for (int i = 0; i < wValues.Length; i++)
            {
                OracleState s = Seed();
                s.X[0] = wValues[i];
                RunCase(tally, $"W1 NEG {wValues[i]:X8}", new byte[] { 0x90 }, s);
            }
            // Clean upper parts (same class as the Add/Abs width findings): the
            // functional Neg's carry (`value == 0`) and overflow (`value ==
            // 0x80`) tests compare the FULL 32-bit register, so W-typed garbage
            // above a BY/H operand hides the zero/min-negative cases where the
            // microcode's TYP-masked 74181 sets C/O. Same functional-CPU width
            // bug pinned by ByHArithWidthCarry_KnownFunctionalCpuDiscrepancy_Probe.
            for (int i = 0; i < ByteValues.Length; i++)
            {
                OracleState s = Seed();
                s.X[1] = ByteValues[i];
                RunCase(tally, $"BY2 NEG {ByteValues[i]:X2}", new byte[] { 0xFE, 0x09 }, s);
                OracleState s2 = Seed();
                s2.X[2] = HalfValues[i];
                RunCase(tally, $"H3 NEG {HalfValues[i]:X4}", new byte[] { 0xFE, 0x0E }, s2);
            }
            tally.AssertAndPrint();
        }

        /// <summary>ABS (entries 000045B + the conditional-ALU word 001147B:
        /// negative -> 0-Rn, else pass) for BY/H/W. C seeded 0: the functional
        /// Abs never touches C while the microcode's ST,SAVA writes it (0 from
        /// both the subtract-borrow and the pass-through logic function).</summary>
        [Test]
        public void Oracle_Abs()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("ABS");
            uint[] wValues = { 0, 1, 0xFFFFFFFF, 0x80000000, 0x7FFFFFFF, 0xFFFF8000 };
            for (int i = 0; i < wValues.Length; i++)
            {
                OracleState s = Seed();
                s.X[3] = wValues[i];
                RunCase(tally, $"W4 ABS {wValues[i]:X8}", new byte[] { 0xFF, 0x0B }, s);
            }
            // Clean upper parts (see the BY/H arithmetic seeding note): the
            // functional Abs leaves a POSITIVE BY/H value's register unmasked
            // and computes Z over the full word, where the microcode's ORT'd
            // pass-through (001147B false path, F,BDIR) zero-fills and flags at
            // the typed width - the manual's own "byte and halfword absolute
            // value will clear the upper part of the register" (ch.10.15).
            // FUNCTIONAL-CPU BUG, pinned in
            // ByHAbsUpperClear_KnownFunctionalCpuDiscrepancy_Probe below.
            for (int i = 0; i < ByteValues.Length; i++)
            {
                OracleState s = Seed();
                s.X[0] = ByteValues[i];
                RunCase(tally, $"BY1 ABS {ByteValues[i]:X2}", new byte[] { 0xFF, 0x00 }, s);
                OracleState s2 = Seed();
                s2.X[1] = HalfValues[i];
                RunCase(tally, $"H2 ABS {HalfValues[i]:X4}", new byte[] { 0xFF, 0x05 }, s2);
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// KNOWN FUNCTIONAL-CPU BUG, pinned (adjudication per the oracle
        /// protocol - the MICROCODE is the authority; the functional CPU is NOT
        /// changed from this package): the functional Add/Subtract read the
        /// FULL 32-bit register and derive C (and O) from the unmasked sum
        /// (`carry = result &gt; 0xFF` for BY), so garbage in the upper register
        /// part leaks into the byte/halfword carry. The real microcode's entry
        /// 000047B runs the 74181 over TYP-masked operands - the carry is the
        /// carry out of bit 7/15, upper parts excluded. Correct programs never
        /// see the difference (every BY/H register write zero-fills the upper
        /// part per §7.4), which is why this survived: it takes a W-typed write
        /// followed by a BY-typed add on the same register.
        /// </summary>
        [Test]
        public void ByHArithWidthCarry_KnownFunctionalCpuDiscrepancy_Probe()
        {
            OracleState s = Seed();
            s.X[0] = 0xAAAAAA01;        // byte 0x01 under W-typed garbage
            s.X[1] = 0xBBBBBB02;        // byte 0x02 under W-typed garbage
            OracleRunner.Result r = OracleRunner.RunBoth(new byte[] { 0xFC, 0x34, 0xD1 }, s);   // BY1 + BY2

            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Diverge),
                "expected the known BY-arithmetic width-carry discrepancy - if this MATCHES, the "
                + "functional CPU now derives C from the typed width and the corpus can seed garbage uppers");
            Assert.That(r.Diff, Is.EqualTo("C=00000001!=00000000"),
                "the ONLY difference must be the C bit (functional sums the full 32-bit registers; "
                + "the microcode's TYP,BY-masked 74181 sees 0x01+0x02 - no byte carry)");
            TestContext.Out.WriteLine("KNOWN FUNCTIONAL-CPU BUG (documented, not fixed here): "
                + "Add/Subtract carry over the unmasked 32-bit register content. Diff: " + r.Diff);
        }

        /// <summary>
        /// KNOWN FUNCTIONAL-CPU BUG, pinned: the functional Abs writes a
        /// POSITIVE BY/H value back UNMASKED (upper garbage kept) and computes
        /// Z over the full word; the microcode's pass-through (001147B F,BDIR
        /// with ORT) zero-fills the register and flags at the typed width -
        /// which is also what the manual demands (ch.10.15: "byte and halfword
        /// absolute value will clear the upper part of the register").
        /// </summary>
        [Test]
        public void ByHAbsUpperClear_KnownFunctionalCpuDiscrepancy_Probe()
        {
            OracleState s = Seed();
            s.X[0] = 0xAAAAAA00;        // byte 0x00 (positive) under W-typed garbage
            OracleRunner.Result r = OracleRunner.RunBoth(new byte[] { 0xFF, 0x00 }, s);   // BY1 ABS

            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Diverge),
                "expected the known BY-ABS upper-clear discrepancy - if this MATCHES, the functional "
                + "CPU now masks the positive path and the corpus can seed garbage uppers");
            Assert.That(r.Diff, Is.EqualTo("W1=AAAAAA00!=00000000; Z=00000000!=00000001"),
                "the ONLY differences must be the unmasked register and the word-width Z "
                + "(functional keeps the upper garbage; the microcode zero-fills per ch.10.15)");
            TestContext.Out.WriteLine("KNOWN FUNCTIONAL-CPU BUG (documented, not fixed here): "
                + "Abs keeps the upper register part on the positive BY/H path. Diff: " + r.Diff);
        }

        /// <summary>ADDC/SUBC (add/subtract with the main-status carry, entries
        /// 000135B/000136B `CRY,STAT`) - the carry-in pin, both C polarities.</summary>
        [Test]
        public void Oracle_AddcSubc()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("ADDC/SUBC");
            uint[,] pairs =
            {
                { 0x00000001, 0x00000002 },
                { 0xFFFFFFFF, 0x00000001 },     // carry out
                { 0x7FFFFFFF, 0x00000001 },     // overflow
                { 0x00000000, 0x00000000 },
                { 0x80000000, 0x80000000 },
                { 5, 3 },
                { 3, 5 },
            };
            for (int i = 0; i < pairs.GetLength(0); i++)
            {
                for (int c = 0; c <= 1; c++)
                {
                    OracleState s = Seed();
                    s.X[0] = pairs[i, 0];
                    s.X[1] = pairs[i, 1];
                    s.Cry = c;
                    RunCase(tally, $"W1 ADDC W2 pair{i} C={c}", new byte[] { 0xFE, 0x40, 0xD1 }, s);

                    OracleState s2 = Seed();
                    s2.X[0] = pairs[i, 0];
                    s2.X[1] = pairs[i, 1];
                    s2.Cry = c;
                    RunCase(tally, $"W1 SUBC W2 pair{i} C={c}", new byte[] { 0xFE, 0x44, 0xD1 }, s2);
                }
            }
            // Memory operand through ADDC.
            OracleState sm = Seed();
            sm.X[2] = 0x10;
            sm.Cry = 1;
            RunCase(tally, "W3 ADDC mem C=1", new byte[] { 0xFE, 0x42, 0xC1, 0x14 }, sm,
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0x20) });
            tally.AssertAndPrint();
        }

        /// <summary>INVC (NOT Rn + C, entries 000044B + 001146B `CRY,STAT`).
        /// O seeded 0: the wraparound case (~op + 1 overflowing at 0x80000000)
        /// sets O through the microcode's plain ST,SAVA where the functional
        /// SetStatusZSC leaves O alone - same preserve-vs-reset class as the 3b
        /// StatusClear finding; values below avoid asserting on the difference
        /// only by seeding O=0 (both sides then agree on every case here,
        /// including 0x80000000 + C=1 where MOvfl=1 on the micro side... which
        /// the functional also cannot represent - kept OUT of the pairs and
        /// pinned in <see cref="Invc_OverflowStatus_KnownFunctionalCpuDiscrepancy_Probe"/>).</summary>
        [Test]
        public void Oracle_Invc()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("INVC");
            uint[] values = { 0, 1, 0xFFFFFFFF, 0x12345678, 0x7FFFFFFF };
            for (int i = 0; i < values.Length; i++)
            {
                for (int c = 0; c <= 1; c++)
                {
                    if (values[i] == 0 && c == 1)
                    {
                        // ~0 + 1 wraps to 0 WITH carry-out on the microcode's
                        // 74181; the functional Invc adds in 32-bit uint space
                        // (`(~value) + carry` wraps before the ulong widening)
                        // and never sees the carry - a FUNCTIONAL-CPU BUG,
                        // pinned in Invc_WrapCarry probe below.
                        continue;
                    }
                    OracleState s = Seed();
                    s.X[1] = values[i];
                    s.Cry = c;
                    RunCase(tally, $"W2 INVC {values[i]:X8} C={c}", new byte[] { 0xFF, 0x11 }, s);
                }
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// KNOWN FUNCTIONAL-CPU BUG, pinned: INVC of 0 with C=1 is ~0 + 1 =
        /// 0 with CARRY OUT on the microcode's 74181 (001146B `ALU,A-B-1
        /// CRY,STAT`, sum 0x100000000). The functional Invc computes
        /// `(~value) + carry` in 32-bit uint space - the sum wraps BEFORE the
        /// ulong widening, so `newCarry = result64 &gt; 0xFFFFFFFF` can never
        /// fire. Microcode is the authority; not fixed from this package.
        /// </summary>
        [Test]
        public void Invc_WrapCarry_KnownFunctionalCpuDiscrepancy_Probe()
        {
            OracleState s = Seed();
            s.X[1] = 0;
            s.Cry = 1;
            OracleRunner.Result r = OracleRunner.RunBoth(new byte[] { 0xFF, 0x11 }, s);   // W2 INVC

            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Diverge),
                "expected the known INVC wrap-carry discrepancy - if this MATCHES, the functional "
                + "CPU now widens before adding and the case can join the corpus");
            Assert.That(r.Diff, Is.EqualTo("C=00000000!=00000001"),
                "the ONLY difference must be the C bit (functional wraps in uint space; the 74181 carries out)");
            TestContext.Out.WriteLine("KNOWN FUNCTIONAL-CPU BUG (documented, not fixed here): "
                + "Invc's uint-space wrap loses the carry-out. Diff: " + r.Diff);
        }

        /// <summary>
        /// THE 3c O-FLAG PROBE (same protocol as the 3b StatusClear probe): the
        /// microcode's INVC continuation 001146B ends in a plain ST,SAVA, so
        /// ~0x80000000 + C=1 = 0x80000000 raises the byte-verified 74181 signed
        /// overflow and SAVA writes O=1. The functional Invc's SetStatusZSC
        /// PRESERVES O (sets Z/S/C only). MICROCODE IS THE AUTHORITY; the
        /// functional CPU is not changed from this package. This probe goes red
        /// the day the functional CPU starts writing O on INVC.
        /// </summary>
        [Test]
        public void Invc_OverflowStatus_KnownFunctionalCpuDiscrepancy_Probe()
        {
            OracleState s = Seed();
            s.X[1] = 0x80000000;
            s.Cry = 1;
            s.Ovfl = 0;
            OracleRunner.Result r = OracleRunner.RunBoth(new byte[] { 0xFF, 0x11 }, s);   // W2 INVC

            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Diverge),
                "expected the known INVC O-flag discrepancy - if this MATCHES, the functional CPU "
                + "now writes O on INVC and the case can join the corpus");
            Assert.That(r.Diff, Is.EqualTo("O=00000000!=00000001"),
                "the ONLY difference must be the O bit (functional preserves, microcode's SAVA writes MOvfl)");
            TestContext.Out.WriteLine("KNOWN FUNCTIONAL-CPU DISCREPANCY (documented, not fixed here): "
                + "Invc's SetStatusZSC preserves O where the microcode's ST,SAVA at 001146B writes it. Diff: " + r.Diff);
        }

        /// <summary>CLR (`tn CLR` register clear, entry 000137B; `Fn CLR`
        /// entry 000140B - the TYP,F register destination). C/O seeded 0
        /// (functional sets Z/S only).</summary>
        [Test]
        public void Oracle_Clr()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("CLR");
            for (int n = 0; n < 4; n++)
            {
                OracleState s = Seed();                     // sentinel register values
                RunCase(tally, $"CLR R{n + 1}", new byte[] { (byte)(0x84 + n) }, s);
                OracleState sf = Seed();
                RunCase(tally, $"F{n + 1} CLR", new byte[] { (byte)(0x88 + n) }, sf);
            }
            tally.AssertAndPrint();
        }

        /// <summary>STZ (write zero to the operand, entry 000142B) and SET1
        /// (write one, entry 000147B) - the OperandDest shape, memory cells
        /// CHECKED and register operands exercised. C/O seeded 0 for STZ
        /// (functional sets Z/S only); SET1 clears all four on both sides.</summary>
        [Test]
        public void Oracle_Stz_Set1()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("STZ/SET1");

            // W STZ to memory - the stored word is the compared artifact.
            OracleState s = Seed();
            RunCase(tally, "W STZ local:B", new byte[] { 0x4A, 0xC1, 0x14 }, s,
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0xDEADBEEF) },
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0) });
            // BY STZ: neighbors must stay (checked through a wider cell).
            OracleState sb = Seed();
            RunCase(tally, "BY STZ local:B", new byte[] { 0x48, 0xC1, 0x14 }, sb,
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0x11223344) },
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0) });
            // H STZ record short.
            OracleState sh = Seed();
            RunCase(tally, "H STZ record:S", new byte[] { 0x49, 0x82 }, sh,
                new MemCell[] { new MemCell(RecordBase + 8, 4, 0xCAFEBABE) },
                new MemCell[] { new MemCell(RecordBase + 8, 4, 0) });
            // W STZ to a REGISTER operand (the ORD/redirect register path).
            OracleState sr = Seed();
            RunCase(tally, "W STZ W3", new byte[] { 0x4A, 0xD2 }, sr);

            // SET1 - same spread.
            OracleState t = Seed();
            RunCase(tally, "W SET1 local:B", new byte[] { 0x4D, 0xC1, 0x18 }, t,
                new MemCell[] { new MemCell(LocalBase + 0x18, 4, 0xFFFFFFFF) },
                new MemCell[] { new MemCell(LocalBase + 0x18, 4, 0) });
            OracleState tb = Seed();
            RunCase(tally, "BY SET1 local:B", new byte[] { 0xFC, 0x87, 0xC1, 0x14 }, tb,
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0x11223344) },
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0) });
            OracleState th = Seed();
            RunCase(tally, "H SET1 absolute", new byte[] { 0xFC, 0x88, 0xC4, 0x00, 0x00, 0x67, 0x40 }, th,
                new MemCell[] { new MemCell(0x6740, 4, 0x55667788) },
                new MemCell[] { new MemCell(0x6740, 4, 0) });
            OracleState tr = Seed();
            RunCase(tally, "W SET1 W4", new byte[] { 0x4D, 0xD3 }, tr);
            tally.AssertAndPrint();
        }

        /// <summary>INCR/DECR (operand read-modify-write, entries 000154B/
        /// 000160B - the `PASSAA AA,EA1` RMW idiom): memory cells checked,
        /// register operands, byte/halfword widths, carry/overflow edges.
        /// NOTE the opcode relabel vs the map doc: BY INCR = 176212B,
        /// H INCR = 116B, W INCR = 117B (functional decoder +
        /// instructions.json; the doc's "116,117,120 = BY/H/W" was wrong -
        /// 120B is F INCR). This corpus GRADES the relabeled rows.</summary>
        [Test]
        public void Oracle_Incr_Decr()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("INCR/DECR");
            uint[] wValues = { 0, 5, 0xFFFFFFFF, 0x7FFFFFFF, 0x80000000 };
            for (int i = 0; i < wValues.Length; i++)
            {
                // W INCR memory (checked cell).
                OracleState s = Seed();
                RunCase(tally, $"W INCR mem {wValues[i]:X8}", new byte[] { 0x4F, 0xC1, 0x14 }, s,
                    new MemCell[] { new MemCell(LocalBase + 0x14, 4, wValues[i]) },
                    new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0) });
                // W DECR memory.
                OracleState s2 = Seed();
                RunCase(tally, $"W DECR mem {wValues[i]:X8}", new byte[] { 0x51, 0xC1, 0x14 }, s2,
                    new MemCell[] { new MemCell(LocalBase + 0x14, 4, wValues[i]) },
                    new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0) });
                // W INCR of a register operand.
                OracleState s3 = Seed();
                s3.X[1] = wValues[i];
                RunCase(tally, $"W INCR W2 {wValues[i]:X8}", new byte[] { 0x4F, 0xD1 }, s3);
                // W DECR of a register operand.
                OracleState s4 = Seed();
                s4.X[2] = wValues[i];
                RunCase(tally, $"W DECR W3 {wValues[i]:X8}", new byte[] { 0x51, 0xD2 }, s4);
            }
            // BY/H widths: wraparound at the element size, neighbors untouched.
            OracleState sb = Seed();
            RunCase(tally, "BY INCR mem 0xFF", new byte[] { 0xFC, 0x8A, 0xC1, 0x14 }, sb,
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0xFF223344) },
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0) });
            OracleState sb2 = Seed();
            RunCase(tally, "BY DECR mem 0x00", new byte[] { 0xFC, 0x8C, 0xC1, 0x14 }, sb2,
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0x00223344) },
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0) });
            OracleState sh = Seed();
            RunCase(tally, "H INCR mem 0x7FFF", new byte[] { 0x4E, 0xC1, 0x14 }, sh,
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0x7FFF3344) },
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0) });
            OracleState sh2 = Seed();
            RunCase(tally, "H DECR mem 0x8000", new byte[] { 0xFC, 0x8D, 0xC1, 0x14 }, sh2,
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0x80003344) },
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0) });
            tally.AssertAndPrint();
        }
    }
}
