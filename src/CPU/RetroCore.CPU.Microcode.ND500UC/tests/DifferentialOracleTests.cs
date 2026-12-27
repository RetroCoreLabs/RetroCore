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
    /// MILESTONE 3b part B: the FIRST differential-oracle corpus - every
    /// instruction family the microword engine currently supports, run with
    /// seeded variations through BOTH the microword <see cref="CpuND500UC"/>
    /// (real CONT-STORE-10611 microcode, under test) and the functional CpuND500
    /// (answer key), asserting ZERO DIVERGE per family and counting UNSUPPORTED
    /// as coverage data (see <see cref="OracleRunner"/>).
    /// </summary>
    /// <remarks>
    /// <para><b>Seeding convention.</b> Arithmetic families (add/sub) seed all
    /// four flags freely - both engines overwrite Z/C/S/O. NON-arithmetic
    /// families (load/store/move/logical/inv) seed C=O=0: the microcode's
    /// ST,SAVA saves ALL four micro flags and a logic function produces
    /// MCry=MOvfl=0, so C and O are CLEARED on the micro side (backed by the
    /// ND-05.009.4 rule "all data status bits not mentioned are reset"), while
    /// the functional CPU's SetStatusZS PRESERVES C/O. That known functional-CPU
    /// discrepancy is pinned separately in
    /// <see cref="StatusClear_BothLanesClearCandO"/> - the
    /// zero-diverge corpus is not allowed to hide behind it, so it simply avoids
    /// seeding the bits the two sides treat differently.</para>
    /// <para><b>GO grading limit.</b> The `go`/`noop` map rows are
    /// FamilyInferred between the two IDENTICAL bare `JMPMAP PRF,EOP SLOW2`
    /// words 000266B/000452B - the oracle grades the SEMANTICS (dispatch,
    /// displacement, P) but cannot distinguish which of the two identical words
    /// each opcode really maps to.</para>
    /// </remarks>
    [TestFixture]
    public class DifferentialOracleTests
    {
        private const uint Prog = OracleRunner.Program;     // 0x5000
        private const uint LocalBase = 0x6000;              // B register / local data area
        private const uint RecordBase = 0x6800;             // R register / record data area

        /// <summary>Fresh seed with sentinel values in every untouched register
        /// (a stray write on either side shows up in the diff).</summary>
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

        // Operand value pairs exercising zero / negative / carry / overflow edges.
        private static readonly uint[,] AddPairs =
        {
            { 0x00000000, 0x00000000 },     // 0+0: Z, no C
            { 0x00000005, 0xFFFFFFFB },     // 5+(-5): Z + C
            { 0x7FFFFFFF, 0x00000001 },     // overflow to sign
            { 0x80000000, 0x80000000 },     // C + O + Z
            { 0xFFFFFFFF, 0x00000001 },     // Z + C
            { 0xFFFFFFFF, 0xFFFFFFFF },     // C + S
            { 0x80000000, 0x00000001 },     // S only
            { 0x7FFFFFFF, 0x7FFFFFFF },     // O + S
            { 0x12345678, 0x11111111 },     // plain positive
            { 0x00000001, 0x00000002 },     // plain small
        };

        /// <summary>W register-to-register ADD (opcodes 124B-127B, entry 000047B).</summary>
        [Test]
        public void Oracle_WAdd_Register()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("W+ reg");
            for (int i = 0; i < AddPairs.GetLength(0); i++)
            {
                OracleState s = Seed();
                s.X[0] = AddPairs[i, 0];
                s.X[1] = AddPairs[i, 1];
                // Alternate the seeded flags so a non-updating side would show.
                s.Zro = i & 1;
                s.Cry = (i >> 1) & 1;
                s.Sgn = i & 1;
                s.Ovfl = (i >> 1) & 1;
                RunCase(tally, $"W1+W2 pair{i}", new byte[] { 0x54, 0xD1 }, s);

                // The other register direction through the same entry.
                OracleState s2 = Seed();
                s2.X[2] = AddPairs[i, 0];
                s2.X[3] = AddPairs[i, 1];
                RunCase(tally, $"W3+W4 pair{i}", new byte[] { 0x56, 0xD3 }, s2);
            }
            tally.AssertAndPrint();
        }

        /// <summary>W ADD with short constants (sign-extended 6-bit, address codes
        /// 000B-077B) and data-part constants (0xCD/0xCE/0xCF, unsigned).</summary>
        [Test]
        public void Oracle_WAdd_Constants()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("W+ const");
            byte[] shortCodes = { 0x00, 0x01, 0x02, 0x1F, 0x20, 0x3F };
            uint[] regValues = { 0, 5, 0xFFFFFFFE, 0x7FFFFFFF, 0x80000000 };
            for (int c = 0; c < shortCodes.Length; c++)
            {
                for (int v = 0; v < regValues.Length; v++)
                {
                    OracleState s = Seed();
                    s.X[0] = regValues[v];
                    RunCase(tally, $"W1+:S {shortCodes[c]:X2} reg {regValues[v]:X8}",
                        new byte[] { 0x54, shortCodes[c] }, s);
                }
            }

            // Data-part constants: byte / halfword / word, unsigned.
            OracleState sb = Seed();
            sb.X[1] = 0x00000010;
            RunCase(tally, "W2+0xFF:B", new byte[] { 0x55, 0xCD, 0xFF }, sb);
            OracleState sh = Seed();
            sh.X[1] = 0x00000010;
            RunCase(tally, "W2+0x8000:H", new byte[] { 0x55, 0xCE, 0x80, 0x00 }, sh);
            OracleState sw = Seed();
            sw.X[1] = 0x00000001;
            RunCase(tally, "W2+0x7FFFFFFF:W", new byte[] { 0x55, 0xCF, 0x7F, 0xFF, 0xFF, 0xFF }, sw);
            OracleState sw2 = Seed();
            sw2.X[1] = 0x00000001;
            RunCase(tally, "W2+0xFFFFFFFF:W", new byte[] { 0x55, 0xCF, 0xFF, 0xFF, 0xFF, 0xFF }, sw2);
            tally.AssertAndPrint();
        }

        /// <summary>W ADD with MEMORY operands - the full addressing-mode spread
        /// (milestone 3b part A) against the functional decoder.</summary>
        [Test]
        public void Oracle_WAdd_MemoryModes()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("W+ mem");
            uint[] memValues = { 0x00000001, 0xFFFFFFFB };
            for (int v = 0; v < memValues.Length; v++)
            {
                uint mv = memValues[v];

                // local short d=2 -> ea = B + 8
                Run1(tally, $"local:S v{v}", new byte[] { 0x54, 0x42 }, LocalBase + 8, mv);
                // local :B d=0x14
                Run1(tally, $"local:B v{v}", new byte[] { 0x54, 0xC1, 0x14 }, LocalBase + 0x14, mv);
                // local :H d=0x0210
                Run1(tally, $"local:H v{v}", new byte[] { 0x54, 0xC2, 0x02, 0x10 }, LocalBase + 0x210, mv);
                // local :W d=0x00000320
                Run1(tally, $"local:W v{v}", new byte[] { 0x54, 0xC3, 0x00, 0x00, 0x03, 0x20 }, LocalBase + 0x320, mv);
                // record short d=3 -> ea = R + 12
                Run1(tally, $"record:S v{v}", new byte[] { 0x54, 0x83 }, RecordBase + 12, mv);
                // record :B d=0x18
                Run1(tally, $"record:B v{v}", new byte[] { 0x54, 0xC9, 0x18 }, RecordBase + 0x18, mv);
                // absolute 0x6300
                Run1(tally, $"absolute v{v}", new byte[] { 0x54, 0xC4, 0x00, 0x00, 0x63, 0x00 }, 0x6300, mv);
                // pre-indexed R2.8:B (0xF5) - W2 = 0x02020202 is too big an address;
                // reseed W2 as a base pointer.
                OracleState sp = Seed();
                sp.X[1] = 0x6400;
                sp.X[0] = 0x100;
                RunCase(tally, $"preindexed v{v}", new byte[] { 0x54, 0xF5, 0x08 }, sp,
                    new MemCell[] { new MemCell(0x6408, 4, mv) });
                // local post-indexed B.4:B(R3) (0xD6), W scale 4, index 3 -> ea = B+4+12
                OracleState spi = Seed();
                spi.X[2] = 3;
                spi.X[0] = 0x200;
                RunCase(tally, $"localPI v{v}", new byte[] { 0x54, 0xD6, 0x04 }, spi,
                    new MemCell[] { new MemCell(LocalBase + 16, 4, mv) });
                // absolute post-indexed 0x6500(R1) (0xE0), index W1... W1 is the add
                // target too - deliberate: both engines must scale the SAME register.
                OracleState sapi = Seed();
                sapi.X[0] = 4;                          // index 4 -> ea = 0x6500 + 16
                RunCase(tally, $"absPI v{v}", new byte[] { 0x54, 0xE0, 0x00, 0x00, 0x65, 0x00 }, sapi,
                    new MemCell[] { new MemCell(0x6510, 4, mv) });
                // local indirect IND(B.0x10:B) (0xC5): pointer cell holds 0x6600
                OracleState sind = Seed();
                sind.X[0] = 0x300;
                RunCase(tally, $"localIND v{v}", new byte[] { 0x54, 0xC5, 0x10 }, sind,
                    new MemCell[] { new MemCell(LocalBase + 0x10, 4, 0x6600), new MemCell(0x6600, 4, mv) });
            }
            tally.AssertAndPrint();

            void Run1(OracleRunner.Tally t, string name, byte[] code, uint cell, uint value)
            {
                OracleState s = Seed();
                s.X[0] = 0x00000100;
                RunCase(t, name, code, s, new MemCell[] { new MemCell(cell, 4, value) });
            }
        }

        /// <summary>W register SUBTRACT (opcodes 140B-143B, entry 000053B:
        /// `ALU,A-B-1 CRY,ONE`) - the borrow/carry-sense probe.</summary>
        [Test]
        public void Oracle_WSub_Register()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("W- reg");
            uint[,] pairs =
            {
                { 5, 3 },                       // no borrow
                { 3, 5 },                       // borrow
                { 0, 0 },                       // zero
                { 5, 5 },                       // zero, no borrow
                { 0, 1 },                       // borrow to -1
                { 0x80000000, 1 },              // overflow
                { 0x7FFFFFFF, 0xFFFFFFFF },     // overflow the other way
                { 0x12345678, 0x00000078 },
            };
            for (int i = 0; i < pairs.GetLength(0); i++)
            {
                OracleState s = Seed();
                s.X[0] = pairs[i, 0];
                s.X[1] = pairs[i, 1];
                s.Cry = i & 1;                  // seeded carry must not leak in (CRY,ONE)
                RunCase(tally, $"W1-W2 pair{i}", new byte[] { 0x60, 0xD1 }, s);
            }
            // Subtract with a memory operand and a short constant.
            OracleState sm = Seed();
            sm.X[0] = 0x1000;
            RunCase(tally, "W1-mem", new byte[] { 0x60, 0xC1, 0x14 }, sm,
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0x0FFF) });
            OracleState sc = Seed();
            sc.X[0] = 5;
            RunCase(tally, "W1-(-1):S", new byte[] { 0x60, 0x3F }, sc);
            tally.AssertAndPrint();
        }

        /// <summary>W logical AND/OR/XOR (entries 000165B/167B/171B) and INV
        /// (entry 000043B). C/O seeded 0 (see the fixture remarks).</summary>
        [Test]
        public void Oracle_WLogical()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("W logical");
            uint[,] pairs =
            {
                { 0xF0F0F0F0, 0x0F0F0F0F },
                { 0xFFFFFFFF, 0x00000000 },
                { 0xAAAAAAAA, 0xAAAAAAAA },
                { 0x80000000, 0x80000000 },
                { 0x00000000, 0x00000000 },
            };
            byte[] ops = { 0xE4, 0xA0, 0xA4 };          // W1 AND / W1 OR / W1 XOR
            for (int o = 0; o < ops.Length; o++)
            {
                for (int i = 0; i < pairs.GetLength(0); i++)
                {
                    OracleState s = Seed();
                    s.X[0] = pairs[i, 0];
                    s.X[1] = pairs[i, 1];
                    RunCase(tally, $"op{ops[o]:X2} pair{i}", new byte[] { ops[o], 0xD1 }, s);
                }
                // Memory operand through the same entry.
                OracleState sm = Seed();
                sm.X[0] = 0xFF00FF00;
                RunCase(tally, $"op{ops[o]:X2} mem", new byte[] { ops[o], 0xC1, 0x14 }, sm,
                    new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0x0FF00FF0) });
            }
            // W INV (one's complement, register-only group 1: 230B-233B).
            uint[] invValues = { 0, 0xFFFFFFFF, 0x12345678, 0x80000000 };
            for (int i = 0; i < invValues.Length; i++)
            {
                OracleState s = Seed();
                s.X[1] = invValues[i];
                RunCase(tally, $"W2 INV {invValues[i]:X8}", new byte[] { 0x99 }, s);
            }
            tally.AssertAndPrint();
        }

        /// <summary>W register LOAD `Wn := &lt;op&gt;` (entry 000002B): register,
        /// constant and the memory modes. C/O seeded 0 (fixture remarks).</summary>
        [Test]
        public void Oracle_WLoad()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("W:= load");
            // Register to register.
            uint[] values = { 0, 1, 0x80000000, 0xCAFEBABE, 0x7FFFFFFF };
            for (int i = 0; i < values.Length; i++)
            {
                OracleState s = Seed();
                s.X[2] = values[i];
                RunCase(tally, $"W2:=W3 {values[i]:X8}", new byte[] { 0x0D, 0xD2 }, s);
            }
            // Constants.
            OracleState sc = Seed();
            RunCase(tally, "W1:=-32:S", new byte[] { 0x0C, 0x20 }, sc);
            OracleState sc2 = Seed();
            RunCase(tally, "W4:=0xFEDC:H", new byte[] { 0x0F, 0xCE, 0xFE, 0xDC }, sc2);
            // Memory modes.
            for (int i = 0; i < values.Length; i++)
            {
                OracleState s = Seed();
                RunCase(tally, $"W1:=local:B {values[i]:X8}", new byte[] { 0x0C, 0xC1, 0x14 }, s,
                    new MemCell[] { new MemCell(LocalBase + 0x14, 4, values[i]) });
                OracleState s2 = Seed();
                RunCase(tally, $"W3:=record:S {values[i]:X8}", new byte[] { 0x0E, 0x81 }, s2,
                    new MemCell[] { new MemCell(RecordBase + 4, 4, values[i]) });
            }
            OracleState sa = Seed();
            RunCase(tally, "W1:=absolute", new byte[] { 0x0C, 0xC4, 0x00, 0x00, 0x66, 0x80 }, sa,
                new MemCell[] { new MemCell(0x6680, 4, 0x13572468) });
            tally.AssertAndPrint();
        }

        /// <summary>W/BY/H STORE `Rn =: &lt;dest&gt;` (entry 000011B): memory modes
        /// with the stored cell CHECKED on both engines, plus the register-
        /// destination redirect. C/O seeded 0 (fixture remarks).</summary>
        [Test]
        public void Oracle_Store()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("=: store");
            uint[] values = { 0, 1, 0x80000000, 0xDEADBEEF };
            for (int i = 0; i < values.Length; i++)
            {
                // W1 =: B.0x14:B - the stored word is the compared artifact.
                OracleState s = Seed();
                s.X[0] = values[i];
                RunCase(tally, $"W1=:local:B {values[i]:X8}", new byte[] { 0x20, 0xC1, 0x14 }, s,
                    null, new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0) });

                // W2 =: record short.
                OracleState s2 = Seed();
                s2.X[1] = values[i];
                RunCase(tally, $"W2=:record:S {values[i]:X8}", new byte[] { 0x21, 0x82 }, s2,
                    null, new MemCell[] { new MemCell(RecordBase + 8, 4, 0) });

                // W3 =: absolute.
                OracleState s3 = Seed();
                s3.X[2] = values[i];
                RunCase(tally, $"W3=:absolute {values[i]:X8}", new byte[] { 0x22, 0xC4, 0x00, 0x00, 0x67, 0x00 }, s3,
                    null, new MemCell[] { new MemCell(0x6700, 4, 0) });
            }

            // BY and H stores: the OR'ed type narrows the write width; the
            // neighbor bytes must stay untouched (checked via a wider cell).
            OracleState sb = Seed();
            sb.X[0] = 0x123456AB;
            RunCase(tally, "BY1=:local:B", new byte[] { 0x1C, 0xC1, 0x14 }, sb,
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0x11223344) },
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0) });
            OracleState sh = Seed();
            sh.X[1] = 0x1234CDEF;
            RunCase(tally, "H2=:local:B", new byte[] { 0xFC, 0x11, 0xC1, 0x14 }, sh,
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0x11223344) },
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0) });

            // Store to a REGISTER destination (the ORMEM redirect).
            OracleState sr = Seed();
            sr.X[0] = 0x13572468;
            RunCase(tally, "W1=:W2", new byte[] { 0x20, 0xD1 }, sr);
            tally.AssertAndPrint();
        }

        // Conditional branches: opcode pairs and the flag that takes them
        // (entries 000270B-000303B; the COND assignments the oracle grades).
        // Flag columns: Z, C, S (O unused by these six condition groups).
        private static readonly object[,] Branches =
        {
            // opcode, name,      taken(Z,C,S),        notTaken(Z,C,S)
            { (byte)0xC4, "if=go",   new[] { 1, 0, 0 }, new[] { 0, 0, 0 } },
            { (byte)0xC6, "if><go",  new[] { 0, 0, 0 }, new[] { 1, 0, 0 } },
            { (byte)0xC8, "if>go",   new[] { 0, 0, 0 }, new[] { 0, 0, 1 } },
            { (byte)0xCA, "if<go",   new[] { 0, 0, 1 }, new[] { 0, 0, 0 } },
            { (byte)0xCC, "if>=go",  new[] { 0, 0, 0 }, new[] { 0, 0, 1 } },
            { (byte)0xCE, "if<=go",  new[] { 1, 0, 0 }, new[] { 0, 0, 0 } },
            { (byte)0xD4, "if>>go",  new[] { 0, 1, 0 }, new[] { 1, 1, 0 } },
            { (byte)0xD6, "if>>=go", new[] { 0, 1, 0 }, new[] { 0, 0, 0 } },
            { (byte)0xD8, "if<<go",  new[] { 0, 0, 0 }, new[] { 0, 1, 0 } },
            { (byte)0xDA, "if<<=go", new[] { 1, 1, 0 }, new[] { 0, 1, 0 } },
        };

        /// <summary>The conditional-branch families (10 of the 12 pairs - the two
        /// K-flag branches need the not-yet-pinned micro K seeding and are left to
        /// a later milestone): taken and not-taken, byte and halfword
        /// displacements, forward and backward.</summary>
        [Test]
        public void Oracle_ConditionalBranches()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("if..go");
            for (int b = 0; b < Branches.GetLength(0); b++)
            {
                byte op = (byte)Branches[b, 0];
                string name = (string)Branches[b, 1];
                int[] taken = (int[])Branches[b, 2];
                int[] notTaken = (int[])Branches[b, 3];

                // Byte displacement +6, taken.
                OracleState st = Seed();
                st.Zro = taken[0];
                st.Cry = taken[1];
                st.Sgn = taken[2];
                RunCase(tally, $"{name} taken", new byte[] { op, 0x06 }, st);

                // Byte displacement +6, not taken.
                OracleState sn = Seed();
                sn.Zro = notTaken[0];
                sn.Cry = notTaken[1];
                sn.Sgn = notTaken[2];
                RunCase(tally, $"{name} not-taken", new byte[] { op, 0x06 }, sn);

                // Byte displacement BACKWARD (-4), taken: target 0x4FFC seeded
                // with NOOPs so the boundary decode lands on a defined byte.
                OracleState sb = Seed();
                sb.Zro = taken[0];
                sb.Cry = taken[1];
                sb.Sgn = taken[2];
                RunCase(tally, $"{name} backward", new byte[] { op, 0xFC }, sb,
                    new MemCell[] { new MemCell(Prog - 4, 4, 0x03030303) });

                // Halfword displacement +0x10 (the odd opcode of the pair), taken.
                OracleState sh = Seed();
                sh.Zro = taken[0];
                sh.Cry = taken[1];
                sh.Sgn = taken[2];
                RunCase(tally, $"{name}:H taken", new byte[] { (byte)(op + 1), 0x00, 0x10 }, sh,
                    new MemCell[] { new MemCell(Prog + 0x10, 4, 0x03030303) });
            }
            tally.AssertAndPrint();
        }

        /// <summary>The unconditional `go` (300B-302B - FamilyInferred rows) and
        /// `noop` (003B): the oracle grades the semantics; the 266B/452B entry
        /// split stays unobservable (identical words - see fixture remarks).</summary>
        [Test]
        public void Oracle_Go_And_Noop()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("go/noop");

            RunCase(tally, "go:B +8", new byte[] { 0xC0, 0x08 }, Seed(),
                new MemCell[] { new MemCell(Prog + 8, 4, 0x03030303) });
            RunCase(tally, "go:B -8", new byte[] { 0xC0, 0xF8 }, Seed(),
                new MemCell[] { new MemCell(Prog - 8, 4, 0x03030303) });
            RunCase(tally, "go:H +0x100", new byte[] { 0xC1, 0x01, 0x00 }, Seed(),
                new MemCell[] { new MemCell(Prog + 0x100, 4, 0x03030303) });
            RunCase(tally, "go:W +0x1000", new byte[] { 0xC2, 0x00, 0x00, 0x10, 0x00 }, Seed(),
                new MemCell[] { new MemCell(Prog + 0x1000, 4, 0x03030303) });
            RunCase(tally, "noop", new byte[] { 0x03 }, Seed());

            tally.AssertAndPrint();
        }

        /// <summary>Deliberate UNSUPPORTED probes - features the engine surfaces
        /// as NotImplementedException (the double-float unit, the :D constant
        /// under a non-double row): counted coverage data, and the probe pins that they
        /// really THROW instead of silently computing garbage. (The 3b probes
        /// BY1+W2 and BY1:= became REAL in 3c - BY/H register destinations
        /// zero-fill per §7.4 - and moved into the widening corpus.)</summary>
        [Test]
        public void Oracle_Unsupported_Probes()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("unsupported probes");

            // (The ALT-prefixed operand probe moved to AltPrefixMilestoneTests
            // in milestone B3 - the 0310B prefix DECODES for real now and the
            // oracle GRADES it; only the domain SWITCH stays a functional-CPU
            // discrepancy, pinned by its own probe there.)
            OracleState s2 = Seed();
            RunCase(tally, "W1+:D constant (0xCC)", new byte[] { 0x54, 0xCC, 0, 0, 0, 0, 0, 0, 0, 1 }, s2);
            // (The 3b float probe F1+ became REAL in milestone 7 - the single-
            // float family runs the true EX,SUM microword; see
            // FloatFamilyOracleTests. The DOUBLE twin D1+ became REAL in B1
            // 2026-09-04 - the 2-operand D arithmetic entries got the D-twin XBL
            // operand delivery and the ORA A-side, so `Dn +/-/*` now compute;
            // see DTwoOpArithmeticOracleTests. Only the W1+:D-constant probe
            // stays unsupported here: a WORD instruction fed an 8-byte :D
            // constant is a genuinely malformed operand shape the microcode has
            // no path for.)

            TestContext.Out.WriteLine(
                $"unsupported probes: match={tally.Match} diverge={tally.Diverge} unsupported={tally.Unsupported}");
            Assert.That(tally.Unsupported, Is.EqualTo(1),
                "the W1+:D-constant probe must surface as NotImplementedException (UNSUPPORTED), not compute");
            Assert.That(tally.Diverge, Is.Zero, "a probe that RAN and diverged means the guard is broken");
        }

        /// <summary>
        /// THE KNOWN FUNCTIONAL-CPU DISCREPANCY, pinned loudly (adjudication per
        /// the oracle protocol - the MICROCODE is the authority, the functional
        /// CPU is NOT changed from this package):
        /// <para>A non-arithmetic instruction with ST,SAVA (load/move/store/
        /// logical) CLEARS the main-status C and O bits on the microword side -
        /// ST,SAVA saves all four micro flags and a 74181 logic function yields
        /// MCry=MOvfl=0; ND-05.009.4's instruction descriptions list only Z and S
        /// for these instructions and state "all data status bits not mentioned
        /// are reset". The functional CpuND500's SetStatusZS (InstructionHelpers)
        /// PRESERVES the previous C/O instead.</para>
        /// <para><b>RESOLVED 2026-09-22 - THE FUNCTIONAL CPU NOW CLEARS C/O TOO, and this test
        /// is flipped to pin the agreement.</b> It was written to stay red until that happened
        /// and to say so: *"if the functional CPU starts clearing C/O this test goes red and the
        /// corpus can drop its C=O=0 seeding restriction."* It went red, and
        /// <c>InstructionHelpers.SetStatusZS</c> now opens with <c>regs.ST.C = false;
        /// regs.ST.O = false;</c> carrying the same citation the microcode side argued from -
        /// ND-05.009.4 6.5.1, *"All data status bits not mentioned are reset"*. Both lanes agree
        /// and the manual agrees with both.</para>
        ///
        /// <para><b>The consequence the old comment promised is now owed:</b> the corpus's
        /// C = O = 0 seeding restriction can be lifted. That is a CORPUS REGENERATION change,
        /// not a change here, and it belongs with the other regeneration work rather than being
        /// done piecemeal.</para>
        /// </summary>
        [Test]
        public void StatusClear_BothLanesClearCandO()
        {
            OracleState s = Seed();
            s.X[2] = 0x00001234;
            s.Cry = 1;
            s.Ovfl = 1;
            OracleRunner.Result r = OracleRunner.RunBoth(new byte[] { 0x0D, 0xD2 }, s);   // W2 := W3

            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match),
                "both lanes must CLEAR C and O on a non-arithmetic ST,SAVA instruction "
                + "(ND-05.009.4 6.5.1: all data status bits not mentioned are reset). A Diverge "
                + "here means one lane went back to PRESERVING them - the functional "
                + "SetStatusZS did exactly that until it was corrected");
            TestContext.Out.WriteLine(
                "C/O clear on a register move: both lanes agree (was a pinned discrepancy until "
                + "the functional SetStatusZS was corrected). Diff: "
                + (r.Diff.Length == 0 ? "(none)" : r.Diff));
        }
    }
}
