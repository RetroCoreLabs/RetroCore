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
    /// MILESTONE 10: differential-oracle verification for the swapper-demand
    /// instruction families mapped in this milestone - MOVE, the pointer-
    /// register load/store cluster (r:= / b:= / r=: / b=:), PUTBI, WCONV,
    /// JUMPG and the integer multiply. Same method as milestones 3b-9: the
    /// same instruction bytes run on the real microcode AND the functional
    /// CpuND500 from the same seeded state; the architectural results are
    /// diffed. Entry carve citations live on the DispatchMap500 rows.
    /// </summary>
    [TestFixture]
    public class SwapperFamilyOracleTests
    {
        private const uint SrcAddr = 0x2020;
        private const uint DstAddr = 0x2040;

        /// <summary>
        /// MOVE (entry 000020B + continuation 001121B): constant -> memory,
        /// memory -> memory, and the BY/H width variants.
        /// </summary>
        [Test]
        public void Oracle_Move()
        {
            var tally = new OracleRunner.Tally("move");

            // W MOVE $18, [DstAddr] (constant source, absolute destination).
            byte[] constToMem =
            {
                0x1A, 0x12, 0xC4, 0x00, 0x00, 0x20, 0x40,
            };
            tally.Count("w move const->mem", OracleRunner.RunBoth(constToMem, new OracleState(),
                memCheck: new[] { new OracleRunner.MemCell(DstAddr, 4, 0) }));

            // W MOVE [SrcAddr], [DstAddr] (memory to memory).
            byte[] memToMem =
            {
                0x1A, 0xC4, 0x00, 0x00, 0x20, 0x20, 0xC4, 0x00, 0x00, 0x20, 0x40,
            };
            tally.Count("w move mem->mem", OracleRunner.RunBoth(memToMem, new OracleState(),
                memSeed: new[] { new OracleRunner.MemCell(SrcAddr, 4, 0xCAFEBABE) },
                memCheck: new[] { new OracleRunner.MemCell(DstAddr, 4, 0), new OracleRunner.MemCell(SrcAddr, 4, 0) }));

            // BY MOVE [SrcAddr], [DstAddr] - byte width, flags from the byte.
            byte[] byMove =
            {
                0x19, 0xC4, 0x00, 0x00, 0x20, 0x20, 0xC4, 0x00, 0x00, 0x20, 0x40,
            };
            tally.Count("by move", OracleRunner.RunBoth(byMove, new OracleState(),
                memSeed: new[] { new OracleRunner.MemCell(SrcAddr, 1, 0x80) },
                memCheck: new[] { new OracleRunner.MemCell(DstAddr, 1, 0) }));

            // H MOVE (two-byte opcode 0xFC14).
            byte[] hMove =
            {
                0xFC, 0x14, 0xC4, 0x00, 0x00, 0x20, 0x20, 0xC4, 0x00, 0x00, 0x20, 0x40,
            };
            tally.Count("h move", OracleRunner.RunBoth(hMove, new OracleState(),
                memSeed: new[] { new OracleRunner.MemCell(SrcAddr, 2, 0x8001) },
                memCheck: new[] { new OracleRunner.MemCell(DstAddr, 2, 0) }));

            tally.AssertAndPrint();
        }

        /// <summary>
        /// The pointer-register loads/stores: r:= (000006B/001112B), b:=
        /// (000007B/001113B), r=: (000015B), b=: (000016B).
        /// </summary>
        [Test]
        public void Oracle_PointerRegisterCluster()
        {
            var tally = new OracleRunner.Tally("ptr-reg");

            byte[] rLoad = { 0x18, 0xC4, 0x00, 0x00, 0x20, 0x20 };     // r := [SrcAddr]
            tally.Count("r:=", OracleRunner.RunBoth(rLoad, new OracleState(),
                memSeed: new[] { new OracleRunner.MemCell(SrcAddr, 4, 0x00003300) }));

            byte[] bLoad = { 0xFC, 0x08, 0xC4, 0x00, 0x00, 0x20, 0x20 };   // b := [SrcAddr]
            tally.Count("b:=", OracleRunner.RunBoth(bLoad, new OracleState { B = 0x1000 },
                memSeed: new[] { new OracleRunner.MemCell(SrcAddr, 4, 0x00002200) }));

            byte[] rStore = { 0xFC, 0x09, 0xC4, 0x00, 0x00, 0x20, 0x40 };  // r =: [DstAddr]
            tally.Count("r=:", OracleRunner.RunBoth(rStore, new OracleState { R = 0x12345678 },
                memCheck: new[] { new OracleRunner.MemCell(DstAddr, 4, 0) }));

            byte[] bStore = { 0xFC, 0x0A, 0xC4, 0x00, 0x00, 0x20, 0x40 };  // b =: [DstAddr]
            tally.Count("b=:", OracleRunner.RunBoth(bStore, new OracleState { B = 0x00654321 },
                memCheck: new[] { new OracleRunner.MemCell(DstAddr, 4, 0) }));

            tally.AssertAndPrint();
        }

        /// <summary>
        /// PUTBI (entries 000214B-000216B + continuation 001467B: the map
        /// doc's continuation table was CORRECTED this milestone - 1467 is
        /// PUTBI, 1475 is SETBI): insert register bit 0 into the operand at
        /// the bit-number operand - both bit polarities, W and BY.
        /// </summary>
        [Test]
        public void Oracle_Putbi()
        {
            var tally = new OracleRunner.Tally("putbi");

            // W2 PUTBI [DstAddr], $5 - register bit = 1 -> SET bit 5.
            byte[] setBit = { 0xFD, 0xDD, 0xC4, 0x00, 0x00, 0x20, 0x40, 0x05 };
            OracleState s1 = new OracleState();
            s1.X[1] = 1;
            tally.Count("w2 putbi set", OracleRunner.RunBoth(setBit, s1,
                memSeed: new[] { new OracleRunner.MemCell(DstAddr, 4, 0x00000F00) },
                memCheck: new[] { new OracleRunner.MemCell(DstAddr, 4, 0) }));

            // W2 PUTBI [DstAddr], $9 - register bit = 0 -> CLEAR bit 9.
            byte[] clrBit = { 0xFD, 0xDD, 0xC4, 0x00, 0x00, 0x20, 0x40, 0x09 };
            OracleState s2 = new OracleState();
            s2.X[1] = 0xFFFFFFFE;                       // bit 0 clear
            tally.Count("w2 putbi clear", OracleRunner.RunBoth(clrBit, s2,
                memSeed: new[] { new OracleRunner.MemCell(DstAddr, 4, 0xFFFFFFFF) },
                memCheck: new[] { new OracleRunner.MemCell(DstAddr, 4, 0) }));

            // BY1 PUTBI [DstAddr], $3 - byte-typed field.
            byte[] bySet = { 0xFD, 0xD4, 0xC4, 0x00, 0x00, 0x20, 0x40, 0x03 };
            OracleState s3 = new OracleState();
            s3.X[0] = 1;
            tally.Count("by1 putbi", OracleRunner.RunBoth(bySet, s3,
                memSeed: new[] { new OracleRunner.MemCell(DstAddr, 1, 0x00) },
                memCheck: new[] { new OracleRunner.MemCell(DstAddr, 1, 0) }));

            tally.AssertAndPrint();
        }

        /// <summary>
        /// WCONV (the 000374B-000431B conversion grid): H -> W (000410B, the
        /// HWTW sign-extend - the swapper's post-RIOM widen) and BY -> W
        /// (000403B, BYTW), register and memory destinations.
        /// </summary>
        [Test]
        public void Oracle_Wconv()
        {
            var tally = new OracleRunner.Tally("wconv");

            // H WCONV r2, r1 - the swapper's exact shape (0xFD50 D1 D0).
            byte[] hRegReg = { 0xFD, 0x50, 0xD1, 0xD0 };
            OracleState s1 = new OracleState();
            s1.X[1] = 0x0000F123;                       // negative halfword -> SX
            tally.Count("h wconv r2,r1", OracleRunner.RunBoth(hRegReg, s1));

            // H WCONV [SrcAddr], [DstAddr] - memory to memory.
            byte[] hMemMem = { 0xFD, 0x50, 0xC4, 0x00, 0x00, 0x20, 0x20, 0xC4, 0x00, 0x00, 0x20, 0x40 };
            tally.Count("h wconv mem", OracleRunner.RunBoth(hMemMem, new OracleState(),
                memSeed: new[] { new OracleRunner.MemCell(SrcAddr, 2, 0x8000) },
                memCheck: new[] { new OracleRunner.MemCell(DstAddr, 4, 0) }));

            // BY WCONV r1, r2 (0xFD4B D0 D1) - positive byte.
            byte[] byRegReg = { 0xFD, 0x4B, 0xD0, 0xD1 };
            OracleState s3 = new OracleState();
            s3.X[0] = 0x0000007F;
            tally.Count("by wconv", OracleRunner.RunBoth(byRegReg, s3));

            tally.AssertAndPrint();
        }

        /// <summary>
        /// MILESTONE 21: HCONV, the BY -> H cell of the same conversion grid
        /// (entry 000402B `ALU,BDIR BSEL=4 D,AM#20 ORB TYP,BY` + continuation
        /// 002701B `ALU,ADIR A,AM#20 ORD TYP,HW MEM,RD1 MEMWR=1 MEMNBY=1
        /// JMPMAP PRF,EOP W,MEM ST,SAVA PASSAA AA,EA2`).
        /// <para>
        /// This closed a plain COVERAGE HOLE: the real SINTRAN swapper runs
        /// `BY hconv` at PSEG offset 0x7F88 (bytes FD 4A) and
        /// <c>DispatchMap500.TwoByte[0x14A]</c> had no row, so the opcode
        /// dispatched to the illegal entry 000453B.
        /// </para>
        /// <para>
        /// The row's TWO independent anchors: (a) the listing's own grid
        /// layout - the BY source subblock 000401B-000405B runs BI, H, W, F, D
        /// and its 3rd cell 000403B is the already-oracle-run BY WCONV; (b) the
        /// opcode side - the functional <c>Hconv.cs</c> and instructions.json
        /// both put BY HCONV at 0xFD4A in the source-major grid [BI, BY, W, F,
        /// D] (H removed, no self-convert). The bytes are the assertion: a
        /// NEGATIVE byte must reach the halfword destination sign-extended,
        /// which only the BSEL=4 (bit 118 = BYTH) B-mux extension gives.
        /// </para>
        /// </summary>
        [Test]
        public void Oracle_Hconv_ByToHalfword()
        {
            var tally = new OracleRunner.Tally("hconv");

            // BY HCONV r1, r2 (0xFD4A D0 D1) - NEGATIVE byte: 0x80 must become
            // 0xFF80 in the halfword destination. Without the BYTH extension
            // the entry's TYP,BY mask would deliver a bare 0x80.
            byte[] negRegReg = { 0xFD, 0x4A, 0xD0, 0xD1 };
            OracleState sNeg = new OracleState();
            sNeg.X[0] = 0x00000080;
            tally.Count("by hconv r1,r2 negative", OracleRunner.RunBoth(negRegReg, sNeg));

            // The same shape with the maximum negative byte and with garbage in
            // the upper register part (the entry reads a BYTE - the garbage must
            // not leak through).
            OracleState sGarbage = new OracleState();
            sGarbage.X[0] = 0x1234FF80;                 // low byte 0x80 -> 0xFF80
            tally.Count("by hconv r1,r2 upper garbage", OracleRunner.RunBoth(negRegReg, sGarbage));

            // Positive byte (Z and S both clear) and zero (Z set).
            OracleState sPos = new OracleState();
            sPos.X[0] = 0x0000007F;
            tally.Count("by hconv r1,r2 positive", OracleRunner.RunBoth(negRegReg, sPos));

            OracleState sZero = new OracleState();
            sZero.X[0] = 0x00000000;
            tally.Count("by hconv r1,r2 zero", OracleRunner.RunBoth(negRegReg, sZero));

            // BY HCONV [SrcAddr], [DstAddr] - memory source, memory destination.
            // The continuation's MEMNBY=1 write at AA,EA2 must store exactly TWO
            // bytes; memCheck reads the halfword back from both CPUs.
            byte[] memMem = { 0xFD, 0x4A, 0xC4, 0x00, 0x00, 0x20, 0x20, 0xC4, 0x00, 0x00, 0x20, 0x40 };
            tally.Count("by hconv mem->mem negative", OracleRunner.RunBoth(memMem, new OracleState(),
                memSeed: new[] { new OracleRunner.MemCell(SrcAddr, 1, 0xF0) },
                memCheck: new[] { new OracleRunner.MemCell(DstAddr, 2, 0) }));

            tally.Count("by hconv mem->mem positive", OracleRunner.RunBoth(memMem, new OracleState(),
                memSeed: new[] { new OracleRunner.MemCell(SrcAddr, 1, 0x2A) },
                memCheck: new[] { new OracleRunner.MemCell(DstAddr, 2, 0) }));

            // Constant source, register destination - the swapper's own shape at
            // PSEG 0x7F88 is `BY hconv <short constant>, <local>`.
            byte[] constReg = { 0xFD, 0x4A, 0x07, 0xD1 };
            tally.Count("by hconv $7,r2", OracleRunner.RunBoth(constReg, new OracleState()));

            tally.AssertAndPrint();
        }

        /// <summary>
        /// JUMPG (entry 000267B: operand VALUE -> DP, PRF,CLEAR/START/JMPMAP)
        /// - the swapper's 29-way dispatch shape: absolute post-indexed table.
        /// </summary>
        [Test]
        public void Oracle_Jumpg()
        {
            var tally = new OracleRunner.Tally("jumpg");

            // JUMPG [0x2020 + 4*W1] with W1 = 1: table entry 1 holds the
            // target; the target instruction (W2 := 7) must execute.
            byte[] code =
            {
                0xB4, 0xE0, 0x00, 0x00, 0x20, 0x20,     // jumpg [0x2020 + 4*W1]
                0x00,                                   // (never reached)
                0x0D, 0x07,                             // target: W2 := 7 (at offset 7)
            };
            OracleState s = new OracleState();
            s.X[0] = 1;
            tally.Count("jumpg", OracleRunner.RunBoth(code, s,
                memSeed: new[]
                {
                    // table[1] = program base + 7 (the W2 := 7 instruction).
                    new OracleRunner.MemCell(SrcAddr + 4, 4, OracleRunner.Program + 7),
                },
                functionalInstructions: 2, microCompletions: 2));

            tally.AssertAndPrint();
        }

        /// <summary>
        /// Wn * (entry 000057B: EX,MUL integer flavor, collect 001104B) - the
        /// trace routine's ring-index multiply.
        /// </summary>
        [Test]
        public void Oracle_MulW()
        {
            var tally = new OracleRunner.Tally("w*");

            byte[] mulConst = { 0x6C, 0xCD, 0x20 };     // W1 * $0x20:B
            OracleState s1 = new OracleState();
            s1.X[0] = 5;
            tally.Count("w1 * const", OracleRunner.RunBoth(mulConst, s1));

            byte[] mulMem = { 0x6D, 0xC4, 0x00, 0x00, 0x20, 0x20 };     // W2 * [SrcAddr]
            OracleState s2 = new OracleState();
            s2.X[1] = 0xFFFFFFFC;                       // -4
            tally.Count("w2 * mem", OracleRunner.RunBoth(mulMem, s2,
                memSeed: new[] { new OracleRunner.MemCell(SrcAddr, 4, 3) }));

            tally.AssertAndPrint();
        }

        /// <summary>
        /// tha=: (176713B = 0xFDCB -> entry 000505B
        /// <c>ALU,ADIR A,AL#7 ORD MEM,RD1 MEMWR=1 MEMNBY=3 JMPMAP PRF,EOP W,MEM ST,SAVA</c>)
        /// - the trap-handler-address STORE, the twin of the already-mapped
        /// tos=: at 000504B (same shape, source AM#7 instead of AL#7).
        /// <para>Reached by cpu-stat at 0x0800474E (<c>tha=: b.0x14</c>) as soon
        /// as its Pascal startup routine actually executes - it was the first
        /// unmapped opcode past the CALL-restart alignment fix.</para>
        /// </summary>
        [Test]
        public void Oracle_ThaStore()
        {
            var tally = new OracleRunner.Tally("tha=:");

            // tha=: [DstAddr] - absolute destination.
            byte[] toAbs = { 0xFD, 0xCB, 0xC4, 0x00, 0x00, 0x20, 0x40 };
            OracleState s1 = new OracleState { Tha = 0x08001628 };
            tally.Count("tha=: abs", OracleRunner.RunBoth(toAbs, s1,
                memCheck: new[] { new OracleRunner.MemCell(DstAddr, 4, 0) }));

            // tha=: b.0x14 - the B-relative form cpu-stat itself executes.
            byte[] toBRel = { 0xFD, 0xCB, 0x45 };
            OracleState s2 = new OracleState { Tha = 0xDEADBEEF, B = DstAddr };
            tally.Count("tha=: b.0x14", OracleRunner.RunBoth(toBRel, s2,
                memCheck: new[] { new OracleRunner.MemCell(DstAddr + 0x14, 4, 0) }));

            // A zero THA must store as zero, not be skipped.
            byte[] zeroCase = { 0xFD, 0xCB, 0xC4, 0x00, 0x00, 0x20, 0x40 };
            OracleState s3 = new OracleState { Tha = 0 };
            tally.Count("tha=: zero", OracleRunner.RunBoth(zeroCase, s3,
                memSeed: new[] { new OracleRunner.MemCell(DstAddr, 4, 0xFFFFFFFF) },
                memCheck: new[] { new OracleRunner.MemCell(DstAddr, 4, 0) }));

            tally.AssertAndPrint();
        }
    }
}
