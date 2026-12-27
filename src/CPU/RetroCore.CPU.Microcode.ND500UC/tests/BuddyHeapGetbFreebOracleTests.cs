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
    /// Wn GETB (177114B-177117B -&gt; entry 000456B) and FREEB (176666B -&gt;
    /// entry 000457B): the STANDALONE heap pair on the REAL microcode, found by
    /// the control-flow reconstruction in
    /// <c>E:\Dev\Ronny\ND500UC\docs\GETB-FREEB-MICROCODE-ENTRY-2026-09-04.md</c>.
    /// </summary>
    /// <remarks>
    /// <para><b>GETB</b>: 000456B <c>JMP 002563B</c>; 002563B reads the ONE BY
    /// operand (ORB TYP,BY) into AM#32 and <c>JSR 002571B</c> (DP := TOS, then
    /// ENTB's allocator 002572B: clear STO, MAXL, walk FLOG from TOS+14B up to
    /// a non-empty list, unlink the head at 002612B-002613B, split pass 1 at
    /// 002616B-002623B zeroing each upper half's next pointer); 002564B
    /// <c>JSR 002624B</c> (unlink write, split pass 2 linking each upper half as
    /// the head of its smaller list); 002565B <c>B,AM#33 ORD JMPMAP PRF,EOP</c>
    /// puts the block in Rn.</para>
    /// <para><b>FREEB</b>: 000457B reads operand 1 (BY) into AM#32 and moves to
    /// operand 2 (PRF,PCONT); 002566B refuses a non-data operand 2 (S2 bit 2,
    /// trap 000627B); 002567B <c>JSR 002643B</c> = RETB's free routine with EA1
    /// = the element's ADDRESS: [element] := FLOG[log] (002647B), FLOG[log] :=
    /// element (002650B); 002570B JMPMAP.</para>
    /// <para>Heap layout per ND-05.009.4 §3.3: MAXL at TOS, STAH/ENDH unused
    /// by the instructions, FLOG0 at TOS+14B, one 4-byte head per log size.
    /// A block of 2^L words is 2^(L+2) bytes.</para>
    /// </remarks>
    [TestFixture]
    public sealed class BuddyHeapGetbFreebOracleTests
    {
        private const uint Tos = 0xF000;                        // TOS = the heap variables base
        private const uint Flog = Tos + 12;                     // FLOG0 (freelist head array)
        private const uint Heap = 0xA000;                       // heap element area

        private static OracleState Seed()
        {
            return new OracleState { Tos = Tos };
        }

        /// <summary>Heap variables: MAXL plus the given freelist heads/links.</summary>
        private static OracleRunner.MemCell[] HeapSeed(uint maxl, params OracleRunner.MemCell[] lists)
        {
            OracleRunner.MemCell[] seed = new OracleRunner.MemCell[1 + lists.Length];
            seed[0] = new OracleRunner.MemCell(Tos, 4, maxl);           // MAXL
            for (int i = 0; i < lists.Length; i++)
            {
                seed[1 + i] = lists[i];
            }
            return seed;
        }

        /// <summary>
        /// Exact size: FLOG[3] holds a two-element list; <c>W1 GETB $3</c>
        /// unlinks the head into W1 and FLOG[3] advances to the second element.
        /// Compared against the functional CpuND500 (Getb.cs + BuddySystem.cs)
        /// register for register and cell for cell.
        /// </summary>
        [Test]
        public void Oracle_Getb_ExactSize()
        {
            byte[] code = { 0xFE, 0x4C, 0x03 };                          // W1 GETB $3
            OracleRunner.MemCell[] seed = HeapSeed(6,
                new OracleRunner.MemCell(Flog + 3 * 4, 4, Heap),        // FLOG[3] -> 0xA000
                new OracleRunner.MemCell(Heap, 4, Heap + 0x100));       // [0xA000].next = 0xA100
            OracleRunner.MemCell[] check =
            {
                new OracleRunner.MemCell(Flog + 3 * 4, 4, 0),           // FLOG[3] after the unlink
                new OracleRunner.MemCell(Heap, 4, 0),                   // the block's first word (untouched)
            };
            var tally = new OracleRunner.Tally("getb exact");
            tally.Count("exact", OracleRunner.RunBoth(code, Seed(), seed, check));
            tally.AssertAndPrint();

            OracleState final = OracleRunner.RunMicroOnly(code, Seed(), seed, check, out uint[] vals);
            Assert.That(final.X[0], Is.EqualTo(Heap), "W1 = the block (002565B ORD)");
            Assert.That(vals[0], Is.EqualTo(Heap + 0x100), "FLOG[3] = the old head's next (002624B)");
            Assert.That(vals[1], Is.EqualTo(Heap + 0x100), "the block's next pointer is left as it was");
            Assert.That(final.P, Is.EqualTo(OracleRunner.Program + 3), "P past the 3-byte instruction");
        }

        /// <summary>
        /// cpu-stat's exact instruction <c>08004149: FE 4C D0  w1 getb r1</c>:
        /// the log size comes from W1 itself (register operand, BY read of R1),
        /// and the block replaces it.
        /// </summary>
        [Test]
        public void Oracle_Getb_RegisterOperand_CpuStatShape()
        {
            byte[] code = { 0xFE, 0x4C, 0xD0 };                          // W1 GETB R1
            OracleState seed = Seed();
            seed.X[0] = 3;
            OracleRunner.MemCell[] mem = HeapSeed(6,
                new OracleRunner.MemCell(Flog + 3 * 4, 4, Heap),
                new OracleRunner.MemCell(Heap, 4, 0));
            OracleRunner.MemCell[] check = { new OracleRunner.MemCell(Flog + 3 * 4, 4, 0) };
            var tally = new OracleRunner.Tally("getb r1");
            tally.Count("cpu-stat shape", OracleRunner.RunBoth(code, seed, mem, check));
            tally.AssertAndPrint();

            OracleState final = OracleRunner.RunMicroOnly(code, seed, mem, check, out uint[] vals);
            Assert.That(final.X[0], Is.EqualTo(Heap), "W1 = the block");
            Assert.That(vals[0], Is.EqualTo(0u), "FLOG[3] emptied (the block's next was 0)");
        }

        /// <summary>
        /// Register field: <c>W3 GETB $3</c> (177116B) lands in W3, W1 untouched -
        /// the four opcodes share entry 000456B and ORD picks the register.
        /// </summary>
        [Test]
        public void Oracle_Getb_W3()
        {
            byte[] code = { 0xFE, 0x4E, 0x03 };                          // W3 GETB $3
            OracleRunner.MemCell[] seed = HeapSeed(6,
                new OracleRunner.MemCell(Flog + 3 * 4, 4, Heap),
                new OracleRunner.MemCell(Heap, 4, 0));
            var tally = new OracleRunner.Tally("getb w3");
            tally.Count("w3", OracleRunner.RunBoth(code, Seed(), seed, null));
            tally.AssertAndPrint();

            OracleState final = OracleRunner.RunMicroOnly(code, Seed(), seed, null, out _);
            Assert.That(final.X[2], Is.EqualTo(Heap), "W3 = the block");
            Assert.That(final.X[0], Is.EqualTo(0u), "W1 untouched");
        }

        /// <summary>
        /// The SPLIT path: FLOG[3] and FLOG[4] are empty, FLOG[5] holds one
        /// 32-word (128-byte) block. The allocator walks up (002610B/002611B),
        /// takes the log-5 block, zeroes the upper halves' next pointers on the
        /// way down (002620B-002623B), then 002624B-002634B link FLOG[4] :=
        /// block+100B bytes and FLOG[3] := block+40B bytes. W1 gets the bottom
        /// eighth. Same cells the ENTB split oracle checks.
        /// </summary>
        [Test]
        public void Oracle_Getb_SplitsLargerBlock()
        {
            byte[] code = { 0xFE, 0x4C, 0x03 };                          // W1 GETB $3
            OracleRunner.MemCell[] seed = HeapSeed(6,
                new OracleRunner.MemCell(Flog + 3 * 4, 4, 0),
                new OracleRunner.MemCell(Flog + 4 * 4, 4, 0),
                new OracleRunner.MemCell(Flog + 5 * 4, 4, Heap),        // one 128-byte block
                new OracleRunner.MemCell(Heap, 4, 0),
                new OracleRunner.MemCell(Heap + 0x40, 4, 0x11111111),   // garbage in the future halves
                new OracleRunner.MemCell(Heap + 0x20, 4, 0x22222222));
            OracleRunner.MemCell[] check =
            {
                new OracleRunner.MemCell(Flog + 5 * 4, 4, 0),           // taken
                new OracleRunner.MemCell(Flog + 4 * 4, 4, 0),           // := block + 0x40
                new OracleRunner.MemCell(Flog + 3 * 4, 4, 0),           // := block + 0x20
                new OracleRunner.MemCell(Heap + 0x40, 4, 0),            // upper half next := 0
                new OracleRunner.MemCell(Heap + 0x20, 4, 0),            // upper quarter next := 0
            };
            var tally = new OracleRunner.Tally("getb split");
            // Two split levels = ~70 microwords (the CS path is 456 2563 2571 2572..2617
            // 2564 2624..2634 with the ladder walked twice each way); lift the runner's
            // 64-word default.
            tally.Count("split 5->3", OracleRunner.RunBoth(code, Seed(), seed, check, budgetOverride: 256));
            tally.AssertAndPrint();

            OracleState final = OracleRunner.RunMicroOnly(code, Seed(), seed, check, out uint[] vals, budgetOverride: 256);
            Assert.That(final.X[0], Is.EqualTo(Heap), "W1 = the bottom eighth");
            Assert.That(vals[0], Is.EqualTo(0u), "FLOG[5] emptied (002624B)");
            Assert.That(vals[1], Is.EqualTo(Heap + 0x40), "FLOG[4] = block + 100B (002633B)");
            Assert.That(vals[2], Is.EqualTo(Heap + 0x20), "FLOG[3] = block + 40B (002633B)");
            Assert.That(vals[3], Is.EqualTo(0u), "upper half's next zeroed (002622B)");
            Assert.That(vals[4], Is.EqualTo(0u), "upper quarter's next zeroed (002622B)");
        }

        /// <summary>
        /// FREEB on the microcode: <c>FREEB $3, 0A000H</c> (absolute operand)
        /// pushes the element AT that address: [element] := old FLOG[3] head,
        /// FLOG[3] := element. Then <c>W1 GETB $3</c> hands the same element
        /// back. Micro-only, because of the discrepancy pinned below.
        /// </summary>
        [Test]
        public void Micro_Freeb_ThenGetb_RoundTrip()
        {
            byte[] code =
            {
                0xFD, 0xB6, 0x03, 0xC4, 0x00, 0x00, 0xA0, 0x00,         // FREEB $3, <abs 0000A000>
                0xFE, 0x4C, 0x03,                                       // W1 GETB $3
            };
            OracleRunner.MemCell[] seed = HeapSeed(6,
                new OracleRunner.MemCell(Flog + 3 * 4, 4, Heap + 0x100),  // FLOG[3] -> 0xA100
                new OracleRunner.MemCell(Heap, 4, 0x33333333));            // element's first word (garbage)
            OracleRunner.MemCell[] check =
            {
                new OracleRunner.MemCell(Flog + 3 * 4, 4, 0),
                new OracleRunner.MemCell(Heap, 4, 0),
            };
            // After FREEB alone: FLOG[3] = 0xA000, [0xA000] = 0xA100.
            OracleState afterFree = OracleRunner.RunMicroOnly(code, Seed(), seed, check, out uint[] v1, microCompletions: 1);
            Assert.That(v1[0], Is.EqualTo(Heap), "FLOG[3] = the freed element (002650B)");
            Assert.That(v1[1], Is.EqualTo(Heap + 0x100), "[element] = the old head (002647B)");
            Assert.That(afterFree.P, Is.EqualTo(OracleRunner.Program + 8), "P past the 8-byte FREEB");

            // After FREEB + GETB: the heap is back where it started and W1 = the element.
            OracleState final = OracleRunner.RunMicroOnly(code, Seed(), seed, check, out uint[] v2, microCompletions: 2);
            Assert.That(final.X[0], Is.EqualTo(Heap), "GETB hands the freed element back");
            Assert.That(v2[0], Is.EqualTo(Heap + 0x100), "FLOG[3] back to the original head");
        }

        /// <summary>
        /// FREEB frees the block AT the second operand's address, and BOTH lanes now agree.
        ///
        /// <para><b>This test used to assert Diverge, and the change is the point.</b> The
        /// functional <c>Freeb.cs</c> read the second operand's VALUE as the element address,
        /// while the microcode never reads that operand's value at all - 002566B has no
        /// <c>ORB</c> and 002646B takes <c>B,EA1</c>, the operand's ADDRESS, which is what the
        /// manual describes ("Write access to the &lt;element&gt; is required", access code
        /// <c>s</c>, §15.14). For an absolute operand the two lanes freed different blocks.</para>
        ///
        /// <para><b>The functional lane has since been corrected</b> (RetroCore
        /// <c>2dbfe0c13</c>, "eight more instructions from the manual"):
        /// <c>Freeb.cs</c> now takes <c>fi.Operands[1].EffectiveAddress</c>. So the tripwire
        /// fired exactly as it was built to - its message was *"if this now matches, the
        /// functional lane changed - re-check both"*, both were re-checked, and the microcode
        /// side was right all along. Flipped to assert Match on 2026-09-22 so it now pins the
        /// AGREEMENT; a regression on either lane fails it again.</para>
        /// </summary>
        [Test]
        public void Freeb_ElementIsOperandAddress_BothLanesAgree()
        {
            byte[] code = { 0xFD, 0xB6, 0x03, 0xC4, 0x00, 0x00, 0xA0, 0x00 };   // FREEB $3, <abs 0000A000>
            OracleRunner.MemCell[] seed = HeapSeed(6,
                new OracleRunner.MemCell(Flog + 3 * 4, 4, Heap + 0x100),
                new OracleRunner.MemCell(Heap, 4, Heap + 0x200),          // the VALUE at 0xA000 (a pointer, if read as one)
                new OracleRunner.MemCell(Heap + 0x200, 4, 0));
            OracleRunner.MemCell[] check =
            {
                new OracleRunner.MemCell(Flog + 3 * 4, 4, 0),
                new OracleRunner.MemCell(Heap, 4, 0),
                new OracleRunner.MemCell(Heap + 0x200, 4, 0),
            };
            OracleRunner.RunMicroOnly(code, Seed(), seed, check, out uint[] vals);
            Assert.That(vals[0], Is.EqualTo(Heap), "microcode: FLOG[3] = the operand's ADDRESS");
            Assert.That(vals[1], Is.EqualTo(Heap + 0x100), "microcode: [0xA000] = old head");
            Assert.That(vals[2], Is.EqualTo(0u), "microcode: [0xA200] untouched");

            OracleRunner.Result r = OracleRunner.RunBoth(code, Seed(), seed, check);
            TestContext.Out.WriteLine("FREEB absolute operand vs functional: " + r.Outcome + " " + r.Diff);
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match),
                "both lanes should free the block AT the operand's address (manual 15.14, access code s). "
                + "A Diverge here means one lane went back to reading the operand's VALUE - the "
                + "functional Freeb.cs did exactly that until RetroCore 2dbfe0c13");
        }
    }
}
