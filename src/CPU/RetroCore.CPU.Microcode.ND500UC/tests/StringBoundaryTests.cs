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
    /// MILESTONE 15: string-instruction BOUNDARY pins. The fn-5 completion
    /// drive exposed that the milestone-14 string machinery was only ever
    /// exercised with LARGE spans (the stats sweep), where an end-boundary
    /// overrun is invisible. The swapper's heap allocator zero-fill
    /// (1000006117 <c>w3 sfill b.64</c>, count = size/4 words) sits DIRECTLY
    /// against the heap free-list headers - one word of overrun destroys the
    /// list (observed: the pass-1 remainder header at piece+0x10 zeroed, the
    /// heap dead by the fourth 76133 pass, the 0o2121 last-resort stealer
    /// entered). These tests pin the EXACT byte extent.
    /// </summary>
    [TestFixture]
    public class StringBoundaryTests
    {
        /// <summary>
        /// W SFILL with a 4-word descriptor fills EXACTLY 16 bytes: the exact
        /// swapper shape (opcode 0xFD8A = 176612B W3 SFILL, LOCAL descriptor
        /// operand b.64 = {count, address}). Sentinels directly after the span
        /// (where the swapper keeps the heap remainder header {next, size})
        /// and directly before it must survive.
        /// </summary>
        [Test]
        public void Sfill_W_Count4_FillsExactly16Bytes()
        {
            const uint BFrame = 0x5800;             // B register (frame)
            const uint Desc = BFrame + 0x34;        // b.64 (octal) = +0x34: {count, addr}
            const uint Fill = 0x6000;               // the fill span
            // The swapper always ZERO-fills (a bi-cleared register precedes
            // every sfill site), so the pin fills 0 over a NONZERO-seeded
            // span - the boundary is what matters: the word after the span is
            // the heap remainder header {next, size}.
            OracleState seed = new OracleState { B = BFrame };
            seed.X[3] = 0;                          // W3 = the fill value (bi3 clr at 1000006116)

            // w3 sfill b.64 - the 1000006117 heap-allocator site bytes.
            byte[] code = { 0xFD, 0x8A, 0x4D };
            var memSeed = new[]
            {
                new OracleRunner.MemCell(Desc, 4, 4),               // descriptor: count = 4 words
                new OracleRunner.MemCell(Desc + 4, 4, Fill),        // descriptor: address
                new OracleRunner.MemCell(Fill - 4, 4, 0xCAFE0000),  // sentinel BEFORE
                new OracleRunner.MemCell(Fill, 4, 0x77777777),      // the 4 words to be zeroed
                new OracleRunner.MemCell(Fill + 4, 4, 0x77777777),
                new OracleRunner.MemCell(Fill + 8, 4, 0x77777777),
                new OracleRunner.MemCell(Fill + 12, 4, 0x77777777),
                new OracleRunner.MemCell(Fill + 16, 4, 0xCAFE0001), // sentinel AFTER = the heap
                new OracleRunner.MemCell(Fill + 20, 4, 0xCAFE0002), //   remainder header cells
            };
            var memCheck = new[]
            {
                new OracleRunner.MemCell(Fill - 4, 4, 0),
                new OracleRunner.MemCell(Fill, 4, 0),
                new OracleRunner.MemCell(Fill + 4, 4, 0),
                new OracleRunner.MemCell(Fill + 8, 4, 0),
                new OracleRunner.MemCell(Fill + 12, 4, 0),
                new OracleRunner.MemCell(Fill + 16, 4, 0),
                new OracleRunner.MemCell(Fill + 20, 4, 0),
            };
            OracleRunner.RunMicroOnly(code, seed, memSeed, memCheck, out uint[] vals);

            Assert.That(vals[0], Is.EqualTo(0xCAFE0000u), "the word BEFORE the fill span is untouched");
            Assert.That(vals[1], Is.Zero, "fill word 0 zeroed");
            Assert.That(vals[2], Is.Zero, "fill word 1 zeroed");
            Assert.That(vals[3], Is.Zero, "fill word 2 zeroed");
            Assert.That(vals[4], Is.Zero, "fill word 3 zeroed - the LAST filled word");
            Assert.That(vals[5], Is.EqualTo(0xCAFE0001u),
                "the word AFTER the fill span is untouched - the swapper's heap remainder header lives here");
            Assert.That(vals[6], Is.EqualTo(0xCAFE0002u), "the second word after the span is untouched");
        }

        /// <summary>
        /// W SHA by -2 (the 6-bit count byte 0o76): 16 >> 2 = 4 with sign
        /// copy - the heap allocator's size-to-words step (1000006064
        /// <c>w sha r1,$76</c>). The first isolated split run returned 12
        /// here - this pin bisects the sha from the surrounding sequence.
        /// </summary>
        [Test]
        public void Sha_W_16_ByMinus2_Is4()
        {
            OracleState seed = new OracleState();
            seed.X[0] = 16;                             // w1 (engine-internal X#0)
            byte[] code = { 0xFC, 0xAD, 0xD0, 0x3E };   // w sha r1,$76
            OracleState end = OracleRunner.RunMicroOnly(code, seed, null, null, out _);
            Assert.That(end.X[0], Is.EqualTo(4u), "16 sha -2 = 4");
        }

        /// <summary>
        /// The 6-bit shift count, differential: shift-count constants encode
        /// negatives in 6 bits ($76 = -2), and BOTH worlds resolve them the
        /// same way - the operand DECODERS sign-extend short constants
        /// 0x20-0x3F (Table 13), and on the microword side the SHC register
        /// additionally truncates its LOAD to 6 bits (the D,SHC write:
        /// TYP,BY hands the ALU byte 0xFE = +254 to the register, and
        /// without the 6-bit truncation the EX shift's range guard zeroed
        /// every swapper shift - the milestone-15 heap corruption). This
        /// agreement pin keeps both facts nailed.
        /// </summary>
        [Test]
        public void ShiftCount_SixBitNegativeConstant_BothEnginesAgree()
        {
            OracleState seed = new OracleState();
            seed.X[0] = 16;                             // w1
            byte[] code = { 0xFC, 0xAD, 0xD0, 0x3E };   // w sha r1,$76 (= -2 in 6 bits)
            OracleRunner.Result r = OracleRunner.RunBoth(code, seed);
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match),
                $"W SHA by the 6-bit -2 must agree: {r.Diff}");
            Assert.That(r.Micro!.X[0], Is.EqualTo(4u), "16 sha -2 = 4");
        }

        /// <summary>
        /// The heap allocator's SPLIT + ZERO-FILL sequence (1000006020-6122),
        /// byte-for-byte, on a staged frame: piece {next 0, size 0x2000} at
        /// the head of the free list, request 16 bytes. The real semantics:
        /// head := piece+16, remainder header {next 0, size 0x1FF0} written
        /// at piece+0x10, then a 4-word zero-fill of the PIECE only. Observed
        /// in-swapper before this pin: the remainder header stayed ZERO and
        /// the free list starved by the fourth 76133 pass (the 0o2121
        /// last-resort stealer).
        /// </summary>
        [Test]
        public void HeapSplitAndFill_RemainderHeaderSurvives()
        {
            const uint BFrame = 0x5800;
            const uint Head = 0x5900;               // the free-list head cell ([0x14D00]'s stand-in)
            const uint Piece = 0x6800;              // the block at the head of the list
            OracleState seed = new OracleState { B = BFrame };

            byte[] code =
            {
                0x0C, 0x46,             // 6020 w1 := b.30        (the piece address)
                0x54, 0x47,             // 6022 w1 + b.34         (+ the 16-byte request)
                0x20, 0xC5, 0x24,       // 6024 w1 =: @b.44       (head := piece+16)
                0x0D, 0xC5, 0x18,       // 6027 w2 := @b.30       (piece.next = 0)
                0x18, 0xC5, 0x24,       // 6032 r := @b.44        (R := new head = the remainder)
                0x21, 0x80,             // 6035 w2 =: r.0         (remainder.next := piece.next)
                0x18, 0x46,             // 6037 r := b.30         (R := the piece)
                0x0E, 0x81,             // 6041 w3 := r.4         (piece.size = 0x2000)
                0x62, 0x47,             // 6043 w3 - b.34         (- 16)
                0x18, 0xC5, 0x24,       // 6045 r := @b.44        (R := the remainder again)
                0x22, 0x81,             // 6050 w3 =: r.4         (remainder.size := 0x1FF0)
                0x0C, 0x47,             // 6062 w1 := b.34        (16)
                0xFC, 0xAD, 0xD0, 0x3E, // 6064 w sha r1,$76      (>> 2 = 4 words)
                0x60, 0x01,             // 6070 w1 - $1
                0x85,                   // 6072 bi2 clr
                0xFD, 0x3F, 0xC5, 0x18, // 6073 w4 laddr @b.30    (the piece address)
                0x23, 0x50,             // 6077 w4 =: b.100
                0xFD, 0x3E, 0xE5, 0x40, // 6101 w3 laddr @b.100+  (the fill cursor)
                0x22, 0x4E,             // 6105 w3 =: b.70        (descriptor: address)
                0x54, 0x01,             // 6107 w1 + $1
                0x20, 0x4D,             // 6111 w1 =: b.64        (descriptor: count = 4)
                0x85,                   // 6113 bi2 clr
                0xCA, 0x06,             // 6114 if < go $6        (skip the fill on negative count)
                0x86,                   // 6116 bi3 clr
                0xFD, 0x8A, 0x4D,       // 6117 w3 sfill b.64     (zero-fill the piece)
            };
            var memSeed = new[]
            {
                new OracleRunner.MemCell(BFrame + 0x18, 4, Piece),      // b.30 = the piece
                new OracleRunner.MemCell(BFrame + 0x1C, 4, 0x10),       // b.34 = the request (16)
                new OracleRunner.MemCell(BFrame + 0x24, 4, Head),       // b.44 = &head
                new OracleRunner.MemCell(Head, 4, Piece),               // head -> piece
                new OracleRunner.MemCell(Piece, 4, 0),                  // piece.next
                new OracleRunner.MemCell(Piece + 4, 4, 0x2000),         // piece.size
                new OracleRunner.MemCell(Piece + 0x18, 4, 0xCAFE0003),  // sentinel past the remainder header
            };
            var memCheck = new[]
            {
                new OracleRunner.MemCell(Head, 4, 0),           // 0: head
                new OracleRunner.MemCell(Piece, 4, 0),          // 1: filled word 0
                new OracleRunner.MemCell(Piece + 4, 4, 0),      // 2: filled word 1
                new OracleRunner.MemCell(Piece + 8, 4, 0),      // 3: filled word 2
                new OracleRunner.MemCell(Piece + 12, 4, 0),     // 4: filled word 3
                new OracleRunner.MemCell(Piece + 0x10, 4, 0),   // 5: remainder.next
                new OracleRunner.MemCell(Piece + 0x14, 4, 0),   // 6: remainder.size
                new OracleRunner.MemCell(Piece + 0x18, 4, 0),   // 7: sentinel
            };
            OracleRunner.RunMicroOnly(code, seed, memSeed, memCheck, out uint[] vals, microCompletions: 25);

            Assert.That(vals[0], Is.EqualTo(Piece + 0x10), "head := the remainder (piece + 16)");
            Assert.That(vals[5], Is.Zero, "remainder.next := 0");
            Assert.That(vals[6], Is.EqualTo(0x1FF0u),
                "remainder.size := 0x2000 - 16 - the store the in-swapper run LOST");
            Assert.That(vals[1], Is.Zero, "fill word 0 zeroed");
            Assert.That(vals[4], Is.Zero, "fill word 3 zeroed");
            Assert.That(vals[7], Is.EqualTo(0xCAFE0003u), "the word past the remainder header is untouched");
        }
    }
}
