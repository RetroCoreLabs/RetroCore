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
    /// MILESTONE 17 - ENTB (275B -&gt; entry 000331B) and RETB/RETBK (177034B/
    /// 177035B -&gt; 000334B/000335B): the buddy-heap frame cluster on the REAL
    /// microcode, differentially oracled against the functional CpuND500
    /// (Entb.cs / Retb.cs / Retbk.cs + Instructionset.BuddySystem.cs).
    /// </summary>
    /// <remarks>
    /// <para><b>The carved ENTB body</b> (002502B-002537B + the allocator sub
    /// 002572B-002634B; entry evidence in the DispatchMap500 milestone-17
    /// comment): interlock C,SEQ (ISE arm 2353B), AM#32 := log size (TYP,BY
    /// ORB), the allocator walks the FLOG freelist ladder at TOS+14B (BMR
    /// one-hot compares vs MAXL, head unlink at 002612B-002615B, the split
    /// walk 002627B-002634B linking each buddy half into its OWN FLOG cell
    /// with a zero next pointer), then the STACK-family frame build with two
    /// buddy extras: [block+14B] := LOG (002506B/002507B - the AUX cell the
    /// stack family never touches) and oldB.SP COPIED to [block+10B]
    /// (002513B/002514B, the ENTF inheritance rule), N (002516B), the FADC
    /// argument walk, PREVB (002531B), then the shared ENTS tail 002444B
    /// (RETA, B, L, AM#37 := -1).</para>
    /// <para><b>The carved RETB tail</b> (002560B-002562B + the free sub
    /// 002642B-002650B): K := 0/1 at the ENTRY word (S1 bit 8 ANDCB/OR -
    /// RETB clears, RETBK sets, ch.13.11), read [B+14B] = LOG and [B+0] =
    /// PREVB, link the released frame to FLOG[LOG] ([block] := old head at
    /// 002647B, FLOG[LOG] := block at 002650B - elements are NOT combined,
    /// section 3.3), then JOIN the plain RET flow at 002543B (B := PREVB,
    /// L := RETA, restart at L).</para>
    /// </remarks>
    [TestFixture]
    public sealed class BuddyFrameFamilyOracleTests
    {
        private const uint Program = OracleRunner.Program;      // 0x5000
        private const uint Target = 0x5100;                     // subroutine entry (ENTB)
        private const uint OldB = 0x6000;                       // caller frame base
        private const uint OldSp = 0xE000;                      // the old frame's SP cell value
        private const uint Tos = 0xF000;                        // TOS = the heap variables base
        private const uint Flog = Tos + 12;                     // FLOG0 (freelist head array)
        private const uint Heap = 0xA000;                       // heap element area

        /// <summary>Assembles CALL -&gt; ENTB log / W1 := 7 / RETB(K) -&gt; W2 := 5.</summary>
        private static byte[] RoundTripProgram(byte logSize, byte retbLow, byte argCount, byte[] callArgs)
        {
            byte[] code = new byte[(int)(Target - Program) + 8];
            int i = 0;
            code[i++] = 0xC3;                               // CALL (303B)
            code[i++] = (byte)(Target >> 24);
            code[i++] = (byte)(Target >> 16);
            code[i++] = (byte)(Target >> 8);
            code[i++] = (byte)(Target & 0xFF);
            code[i++] = argCount;                           // short constant
            for (int a = 0; a < callArgs.Length; a++)
            {
                code[i++] = callArgs[a];
            }
            code[i++] = 0x0D;                               // W2 :=
            code[i++] = 0x05;                               //   5 (after the return)
            while (i < Target - Program)
            {
                code[i++] = 0x03;                           // NOOP pad
            }
            code[i++] = 0xBD;                               // ENTB (275B)
            code[i++] = logSize;                            // <log size/r/BY> short constant
            code[i++] = 0x0C;                               // W1 :=
            code[i++] = 0x07;
            code[i++] = 0xFE;                               // RETB (177034B) / RETBK (177035B)
            code[i++] = retbLow;
            return code;
        }

        private static OracleState Seed()
        {
            return new OracleState { B = OldB, Tos = Tos };
        }

        /// <summary>Heap variables: MAXL and the caller frame's SP cell, plus
        /// the given freelist heads/links.</summary>
        private static OracleRunner.MemCell[] HeapSeed(uint maxl, params OracleRunner.MemCell[] lists)
        {
            OracleRunner.MemCell[] seed = new OracleRunner.MemCell[2 + lists.Length];
            seed[0] = new OracleRunner.MemCell(Tos, 4, maxl);           // MAXL
            seed[1] = new OracleRunner.MemCell(OldB + 8, 4, OldSp);     // oldB.SP
            for (int i = 0; i < lists.Length; i++)
            {
                seed[2 + i] = lists[i];
            }
            return seed;
        }

        /// <summary>
        /// The exact-size round trip: FLOG[3] holds a two-element list; ENTB $3
        /// unlinks the head, builds the frame (PREVB/RETA/SP-inherited/LOG/N),
        /// RETB relinks it - the heap ends where it started and B/L/P and the
        /// K flag round-trip. Frame and heap cells compared against the
        /// functional CpuND500 word by word.
        /// </summary>
        [Test]
        public void Oracle_CallEntbRetb_ExactSize_RoundTrip()
        {
            byte[] code = RoundTripProgram(3, 0x1C, 0, Array.Empty<byte>());
            OracleRunner.MemCell[] seed = HeapSeed(6,
                new OracleRunner.MemCell(Flog + 3 * 4, 4, Heap),        // FLOG[3] -> 0xA000
                new OracleRunner.MemCell(Heap, 4, Heap + 0x100));       // [0xA000].next = 0xA100
            OracleRunner.MemCell[] check =
            {
                new OracleRunner.MemCell(Heap + 0, 4, 0),               // PREVB then RETB's relink next
                new OracleRunner.MemCell(Heap + 4, 4, 0),               // RETA
                new OracleRunner.MemCell(Heap + 8, 4, 0),               // SP (inherited oldB.SP)
                new OracleRunner.MemCell(Heap + 12, 4, 0),              // LOG
                new OracleRunner.MemCell(Heap + 16, 4, 0),              // N
                new OracleRunner.MemCell(Flog + 3 * 4, 4, 0),           // FLOG[3] after the release
            };
            var tally = new OracleRunner.Tally("call/entb/retb exact");
            OracleRunner.Result r = OracleRunner.RunBoth(code, Seed(), seed, check,
                functionalInstructions: 5, microCompletions: 4);
            tally.Count("roundtrip", r);
            tally.AssertAndPrint();

            // Belt and braces vs the MANUAL (ch.13.10 initializations + the
            // section-3.3 release rule), not just the functional twin.
            OracleState final = OracleRunner.RunMicroOnly(code, Seed(), seed, check, out uint[] vals,
                microCompletions: 4);
            Assert.That(vals[0], Is.EqualTo(Heap + 0x100), "released frame's next = the OLD FLOG[3] head (002647B)");
            Assert.That(vals[1], Is.EqualTo(Program + 6), "RETA = the byte after the CALL");
            Assert.That(vals[2], Is.EqualTo(OldSp), "SP cell INHERITED from oldB.SP (002513B/002514B)");
            Assert.That(vals[3], Is.EqualTo(3u), "LOG cell = the log size (002507B)");
            Assert.That(vals[4], Is.EqualTo(0u), "N = 0");
            Assert.That(vals[5], Is.EqualTo(Heap), "FLOG[3] = the released frame (002650B)");
            Assert.That(final.B, Is.EqualTo(OldB), "B restored");
            Assert.That(final.X[0], Is.EqualTo(7u), "callee body ran");
            Assert.That(final.X[1], Is.EqualTo(5u), "caller resumed");
            Assert.That(final.K, Is.EqualTo(0), "RETB clears K (000334B ANDCB S1 bit 8)");
        }

        /// <summary>
        /// The SPLIT path: FLOG[3] is empty, FLOG[5] holds one 32-word block -
        /// the allocator walks UP the ladder (002610B/002611B), unlinks the
        /// log-5 block and splits twice on the way down (002627B-002634B):
        /// FLOG[4] := block+100B bytes, FLOG[3] := block+40B bytes, each with a
        /// zero next pointer (002622B), allocating the bottom eighth. Compared
        /// against the functional AllocateHeapBlock/SplitHeapBlock cell by cell.
        /// </summary>
        [Test]
        public void Oracle_Entb_SplitsLargerBlock()
        {
            byte[] code = RoundTripProgram(3, 0x1C, 0, Array.Empty<byte>());
            OracleRunner.MemCell[] seed = HeapSeed(6,
                new OracleRunner.MemCell(Flog + 5 * 4, 4, Heap),        // FLOG[5] -> 0xA000 (32 words)
                new OracleRunner.MemCell(Heap, 4, 0));                  // single element
            OracleRunner.MemCell[] check =
            {
                new OracleRunner.MemCell(Flog + 5 * 4, 4, 0),           // FLOG[5] emptied
                new OracleRunner.MemCell(Flog + 4 * 4, 4, 0),           // FLOG[4] = buddy at +64 bytes
                new OracleRunner.MemCell(Flog + 3 * 4, 4, 0),           // FLOG[3] = released frame (RETB ran)
                new OracleRunner.MemCell(Heap + 0x40, 4, 0),            // log-4 buddy's next = 0
                new OracleRunner.MemCell(Heap + 0x20, 4, 0),            // log-3 buddy's next = 0
                new OracleRunner.MemCell(Heap + 12, 4, 0),              // allocated frame's LOG
            };
            var tally = new OracleRunner.Tally("entb split");
            OracleRunner.Result r = OracleRunner.RunBoth(code, Seed(), seed, check,
                functionalInstructions: 5, microCompletions: 4);
            tally.Count("split", r);
            tally.AssertAndPrint();

            OracleRunner.RunMicroOnly(code, Seed(), seed, check, out uint[] vals, microCompletions: 4);
            Assert.That(vals[0], Is.EqualTo(0u), "FLOG[5] unlinked");
            Assert.That(vals[1], Is.EqualTo(Heap + 0x40), "FLOG[4] = the upper half (16 words = 64 bytes)");
            Assert.That(vals[2], Is.EqualTo(Heap), "FLOG[3]: the frame came back on release");
            Assert.That(vals[3], Is.EqualTo(0u), "log-4 buddy terminates its list");
            Assert.That(vals[5], Is.EqualTo(3u), "LOG = the requested size, not the source block's");
        }

        /// <summary>
        /// RETBK (177035B -&gt; 000335B): identical release, K SET on return
        /// (the OR twin of RETB's ANDCB - S1 bit 8, the milestone-7 K home).
        /// Also drives an ENTB with one call argument (the FADC walk writes
        /// the argument EA at block+24B like every stack enter).
        /// </summary>
        [Test]
        public void Oracle_CallEntbRetbk_WithArg()
        {
            byte[] arg = { 0xC4, 0x00, 0x00, 0x80, 0x00 };              // absolute 0x8000
            byte[] code = RoundTripProgram(4, 0x1D, 1, arg);
            OracleRunner.MemCell[] seed = HeapSeed(6,
                new OracleRunner.MemCell(Flog + 4 * 4, 4, Heap),
                new OracleRunner.MemCell(Heap, 4, 0));
            OracleRunner.MemCell[] check =
            {
                new OracleRunner.MemCell(Heap + 12, 4, 0),              // LOG = 4
                new OracleRunner.MemCell(Heap + 16, 4, 0),              // N = 1
                new OracleRunner.MemCell(Heap + 20, 4, 0),              // arg1 EA
                new OracleRunner.MemCell(Flog + 4 * 4, 4, 0),           // FLOG[4] after release
            };
            var tally = new OracleRunner.Tally("call/entb/retbk arg");
            OracleRunner.Result r = OracleRunner.RunBoth(code, Seed(), seed, check,
                functionalInstructions: 5, microCompletions: 4);
            tally.Count("retbk", r);
            tally.AssertAndPrint();

            OracleState final = OracleRunner.RunMicroOnly(code, Seed(), seed, check, out uint[] vals,
                microCompletions: 4);
            Assert.That(vals[0], Is.EqualTo(4u), "LOG");
            Assert.That(vals[1], Is.EqualTo(1u), "N");
            Assert.That(vals[2], Is.EqualTo(0x8000u), "argument EA at block+24B");
            Assert.That(vals[3], Is.EqualTo(Heap), "released to FLOG[4]");
            Assert.That(final.K, Is.EqualTo(1), "RETBK sets K (000335B OR S1 bit 8)");
        }
    }
}
