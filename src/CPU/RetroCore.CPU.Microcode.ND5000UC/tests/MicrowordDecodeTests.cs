//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Validates <see cref="Microword"/> decoding against hand-computed values from the raw
    /// B30 image bytes, and the <see cref="MicrowordCache"/> write-through behaviour.
    /// </summary>
    [TestFixture]
    public class MicrowordDecodeTests
    {
        private static string ImagePath(string fileName)
        {
            return Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", fileName);
        }

        /// <summary>
        /// B30 word 1 raw bytes are <c>40 00 00 01 DE 01 60 10 | 00 00 00 00 00 00 2E 9A</c>
        /// (byte-verified). Checks the argument overlays and the top ALU field against values
        /// computed by hand from those bytes.
        /// </summary>
        [Test]
        public void B30_Word1_VersionConstant_DecodesAsComputed()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));
            Microword w = new Microword(cs.Hi[1], cs.Lo[1]);

            Assert.That(w.RawHi, Is.EqualTo(0x40000001DE016010UL));
            Assert.That(w.RawLo, Is.EqualTo(0x0000000000002E9AUL));

            // lo = ...00002E9A: LARG = 0x2E9A (the version constant), ABS_ADDR = 0, SARG = 0x2E9A.
            Assert.That(w.Larg, Is.EqualTo(0x2E9AU));
            Assert.That(w.Sarg, Is.EqualTo((ushort)0x2E9A));
            Assert.That(w.AbsAddr, Is.EqualTo((ushort)0));
            Assert.That(w.Marg, Is.EqualTo((byte)0x9A));

            // hi top bits: 0x40... >> 58 = 0b010000 -> ALU op 4 (ALU,A), carry 0.
            Assert.That(w.AluTrueOp, Is.EqualTo((byte)4));
            Assert.That(w.AluTrueCarry, Is.EqualTo((byte)0));
        }

        /// <summary>
        /// B30 word 7 raw bytes are <c>50 00 00 01 DD 70 B0 00 | 00 00 00 00 00 07 00 38</c>
        /// (byte-verified; the model-byte word). Checks the argument overlays.
        /// </summary>
        [Test]
        public void B30_Word7_ModelConstant_DecodesAsComputed()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));
            Microword w = new Microword(cs.Hi[7], cs.Lo[7]);

            Assert.That(w.RawLo, Is.EqualTo(0x0000000000070038UL));
            Assert.That(w.Larg, Is.EqualTo(0x00070038U), "LARG carries the model constant word");
            Assert.That(w.AbsAddr, Is.EqualTo((ushort)0x0007));
            Assert.That(w.Sarg, Is.EqualTo((ushort)0x0038));
        }

        /// <summary>
        /// RAW-DECODE VERIFICATION for the Domain Information Table (DIT) addressing path, so the
        /// stride / PIA-byte offset / base are pinned from the control-store words themselves and
        /// NOT from MICRO-5800-B30.md (whose printed ORCON constants suffer the known rendering bug,
        /// e.g. 0o326 renders "21", raw 0o41). Dumps the address-arithmetic fields for:
        ///   - CED_TO_DIT (0o12035..0o12043): DPA := BM07 + (CED scaled by a Q=Q+Q doubling loop),
        ///     so the number of doubling words pins the per-domain STRIDE.
        ///   - TRAPSET3 block (0o15072..0o15102): the RD,PHYS reads whose byte feeds SC7 -> the PIA
        ///     decision (0o15100-0o15101); the MARG on the read issued at 0o15075 pins the PIA
        ///     byte's offset within the DIT entry.
        /// Observational: the assertions only sanity-check that the words decoded; read the dumped
        /// values from the test output. See DOMAIN-INFORMATION-TABLE-SYNTHESIS-2026-07-23.md.
        /// </summary>
        /// <summary>
        /// Rung 13 (2026-09-09): CPU-STAT's stack fill `w bmove $0xF0F0F0F0,r1.(0),r2` (a CONSTANT
        /// source = fill mode) went BMOVEW+3 -> +4 -> +5 -> BMOVEWF_FR on the microword round and
        /// computed EA 0xFFF70010 (protect violation); the macro writes dest 4 upward (page fault,
        /// then runs). The LABE says BMOVEW+4 (0o1224) can branch to BMOVEWF_F (fill) and +3 to
        /// BMOVEWF_M (memory source). Dump the words to read the conditions that pick the arm.
        /// </summary>
        /// <summary>
        /// Rung 14 (2026-09-09): SINTRAN's 31B PHYSWR of process 1's segment-0 data capability
        /// (2 bytes 0xC0 0x0D = write-permit | psn 13, PHS 10, offset 0x40) ran natively through
        /// MSG_PHYSWR..MSG_PHYSWRBY1 (run690 trace t=176730) and the bytes landed at flat physical
        /// 0x40/0x41 instead of DIT+0x40; process 1 then filled its stack over the mailbox. Dump the
        /// copy family's memory-op codes: ResolveDataAddressCore translates through MM,PHS only for
        /// RD,PHYS (12) / WR,PHYS (4).
        /// </summary>
        /// <summary>Rung 14 (2026-09-09): DMON/DMOF (macro `dmon`/`dmof` 0o721/0o723 and the
        /// context-load entries) and NEW_PS_1 - which word restores the modus POND bit after DMOF?
        /// In run690 the only D,SPEC,MOD write after the swapper's `dmof` was DMOF_1+4 itself.</summary>
        /// <summary>Rung 15 (2026-09-09): process 1 (CPU-STAT) ended in CLTR_ERR (0o14325, the
        /// self-looping control-store error) at `bi set1 $0x8000B8C+` on the microword round
        /// (run694). Dump CLEARTRS/CLTR* to read which condition routes into it.</summary>
        [Test]
        public void ClearTraps_RawDecodeDump()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));
            TestContext.Out.WriteLine("=== CLEARTRS / CLTR* (0o14310..0o14335) ===");
            DumpRange(cs, "14310", "14335");
            Assert.Pass("observational raw-decode dump");
        }

        /// <summary>
        /// Rung 15 (ND5000UC run696): `w shl r1,$0x25` ends in SHL_NSC_1+1 (0o3270), whose EA0
        /// latch took 0x8E30 (the swapper message address) and the next word trapped with a DATA
        /// page fault on logical 0x8E30 in segment 0 (cap 0xC00D). Which memory op and address
        /// source does 0o3270 carry? Raw decode of the whole SHL tail 0o3260..0o3272.
        /// </summary>
        [Test]
        public void ShlTail_RawDecodeDump()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));
            TestContext.Out.WriteLine("=== SHLW (0o360..0o363) ===");
            DumpRange(cs, "360", "363");
            TestContext.Out.WriteLine("=== SHL_C_1 / SHL_NSC_* (0o3260..0o3272) ===");
            DumpRange(cs, "3260", "3272");
            Assert.Pass("observational raw-decode dump");
        }

        [Test]
        public void DmonDmof_RawDecodeDump()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));
            TestContext.Out.WriteLine("=== DMON 0o721 / DMOF 0o723 ===");
            DumpRange(cs, "721", "724");
            TestContext.Out.WriteLine("=== DMON_1 / DMOF_1 (0o12300..0o12324) ===");
            DumpRange(cs, "12300", "12324");
            TestContext.Out.WriteLine("=== NEW_PS_1 (0o15044..0o15060) ===");
            DumpRange(cs, "15044", "15060");
            Assert.Pass("observational raw-decode dump");
        }

        [Test]
        public void MsgPhysCopy_RawDecodeDump()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));
            TestContext.Out.WriteLine("=== MSG_PHYSRD family (0o15540..0o15577) ===");
            DumpRange(cs, "15540", "15577");
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== MSG_PHYSWR family (0o15600..0o15625) ===");
            DumpRange(cs, "15600", "15625");
            Assert.Pass("observational raw-decode dump");
        }

        [Test]
        public void Bmove_FillPath_RawDecodeDump()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));
            TestContext.Out.WriteLine("=== BMOVEW (0o1220..0o1225): source-kind dispatch ===");
            DumpRange(cs, "1220", "1225");
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== BMOVEWF_M / _FR / _FR1 / _F / _FL (0o6146..0o6172) ===");
            DumpRange(cs, "6146", "6172");
            Assert.Pass("observational raw-decode dump");
        }

        [Test]
        public void Dit_AddressingPath_RawDecodeDump()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));

            TestContext.Out.WriteLine("=== CED_TO_DIT (0o12035..0o12045): stride via Q=Q+Q doubling, DPA := BM07 + Q ===");
            DumpRange(cs, "12035", "12045");

            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== TRAPSET3 block (0o15072..0o15103): DPA-relative DIT reads; SC7 bit0 = PIA ===");
            DumpRange(cs, "15072", "15103");

            Assert.Pass("observational raw-decode dump");
        }

        /// <summary>
        /// Counts the B30 words that use the five destinations OperandRouter still models as
        /// "treated as a plain load", so the next implementation pass is aimed at real sites.
        /// </summary>
        /// <remarks>
        /// <para><b>Why these five and why now</b></para>
        /// On 2026-08-31 <c>G,TOOPS</c> turned out to be a field that ANSWERED instead of throwing:
        /// it was coded as an alias of <c>G,OOPS</c> under the comment "[D: same]", it dispatched
        /// where the hardware only looks, and it silently made every ENTT in the image refuse. No
        /// throw and no failing test could see it. These five destinations carry the same shape of
        /// comment - "treated as a plain L load [D]", "reclock strobe; treated as an NPC load [D]" -
        /// so they are the same risk class and deserve the same check.
        ///
        /// <para><b>What the manual says, and it is not what we implement</b></para>
        /// ND-05.022.1 chapter 8 and manual/mnemonics.md give each a FIXED SOURCE, not a data-bus
        /// write:
        /// <code>
        ///   197 D,IAC,SUML     SUM IS TRANSFERRED TO IAC Y REGISTER
        ///   205 D,IAC,CLKNPC   LA -> NPC
        ///   206 D,IAC,CLKP     NPC -> P
        ///   207 D,IAC,CLKSP    P -> SP
        ///   227 D,DAC,SUMB     SUM IS TRANSFERRED TO DAC B REGISTER
        /// </code>
        /// <c>OperandRouter</c> writes the microword's own value into L/NPC/P/SP/B for all five. For
        /// the three CLK* strobes the manual names a source register that is not that value at all,
        /// so where the two differ the register takes the wrong data - and nothing reports it.
        ///
        /// <para><b>This test does not fix anything, and deliberately asserts nothing about them</b></para>
        /// A count is the FIRST question, not the last: the ALTEN sweep in the sibling test above
        /// found a raw 532 sites collapse to 0 reachable, so "the manual says we are wrong" is not
        /// yet "there is work here". PRINTS the per-destination count and the first sites, so the
        /// answer is a number rather than an argument. Zero sites means the arm is unreachable and
        /// must NOT be implemented on the strength of the manual line alone.
        /// </remarks>
        [Test]
        public void ConstantAnswerDestinations_HowManyB30WordsUseThem()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));

            int[] dests = { 197, 205, 206, 207, 227 };
            string[] names =
            {
                "197 D,IAC,SUML   (manual: SUM -> IAC Y)",
                "205 D,IAC,CLKNPC (manual: LA -> NPC)",
                "206 D,IAC,CLKP   (manual: NPC -> P)",
                "207 D,IAC,CLKSP  (manual: P -> SP)",
                "227 D,DAC,SUMB   (manual: SUM -> DAC B)",
            };

            for (int k = 0; k < dests.Length; k++)
            {
                int count = 0;
                System.Text.StringBuilder sites = new System.Text.StringBuilder();
                for (int a = 0; a < ControlStore.WordCount; a++)
                {
                    Microword w = new Microword(cs.Hi[a], cs.Lo[a]);
                    if (w.Dest != dests[k])
                    {
                        continue;
                    }
                    count++;
                    if (count <= 12)
                    {
                        if (sites.Length != 0)
                        {
                            sites.Append(' ');
                        }
                        sites.Append(System.Convert.ToString(a, 8));
                    }
                }
                TestContext.Out.WriteLine($"  {names[k],-42} sites = {count}");
                if (count != 0)
                {
                    TestContext.Out.WriteLine($"      first (octal): {sites}");
                }
            }

            Assert.Pass("Diagnostic only - read the counts above.");
        }

        /// <summary>
        /// Counts the B30 words that would reach the two unimplemented ALTEN arms.
        /// </summary>
        /// <remarks>
        /// <para><b>Why count before implementing</b></para>
        /// Two of the eleven real field gaps in <c>CpuND5000UC</c> are the ALTEN arms -
        /// <c>ORCON.A value 3</c> and <c>ORCON.D value 3</c>. The plan's standing rule is to
        /// restrict a field's B30 count to REACHABLE sites first, because raw sweeps have twice
        /// invented work that did not exist: <c>ABR,NEXT</c> was 20 raw and 0 reachable,
        /// <c>ORA,ALTEN</c> 532 raw and 0 reachable.
        ///
        /// <para><b>The guards, taken from the call sites rather than guessed</b></para>
        /// <code>
        ///   A-operand   orconA = (Orcon shifted right 2) AND 3, reached only when
        ///               OrEnable != 0 AND AOp == 63          (CpuND5000UC.cs:2465)
        ///   destination orconD = Orcon AND 3                  (CpuND5000UC.cs:3158)
        /// </code>
        /// So a word with ORCON bits set but <c>OrEnable</c> clear, or with a different A-operand
        /// selector, never reaches the arm however its ORCON field decodes - which is exactly how
        /// a raw count of 532 collapses to nothing.
        ///
        /// <para><b>This test PRINTS.</b></para>
        /// It reports raw counts and guard-qualified counts side by side. A guard-qualified count
        /// of zero means the arm is unreachable and there is NOTHING TO IMPLEMENT - which is a
        /// result, not an absence of one.
        /// </remarks>
        [Test]
        public void AltenArms_HowManyB30WordsCouldReachThem()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));

            int rawA = 0, rawD = 0, guardedA = 0, guardedD = 0, orEnabled = 0;
            for (int a = 0; a < ControlStore.WordCount; a++)
            {
                Microword w = new Microword(cs.Hi[a], cs.Lo[a]);
                bool oe = w.OrEnable != 0;
                if (oe) { orEnabled++; }

                if (((w.Orcon >> 2) & 3) == 3) { rawA++; }
                if ((w.Orcon & 3) == 3) { rawD++; }

                // A-operand arm: BOTH guards, exactly as the CPU applies them.
                if (oe && w.AOp == 63 && ((w.Orcon >> 2) & 3) == 3) { guardedA++; }

                // Destination arm: OR_ENABLE is the gate that makes ORCON.D mean anything.
                if (oe && (w.Orcon & 3) == 3) { guardedD++; }
            }

            TestContext.Out.WriteLine($"  words with OR_ENABLE set        : {orEnabled}");
            TestContext.Out.WriteLine($"  ORCON.A == 3   raw              : {rawA}");
            TestContext.Out.WriteLine($"  ORCON.A == 3   AND OrEnable AND AOp==63 : {guardedA}");
            TestContext.Out.WriteLine($"  ORCON.D == 3   raw              : {rawD}");
            TestContext.Out.WriteLine($"  ORCON.D == 3   AND OrEnable     : {guardedD}");
            TestContext.Out.WriteLine(
                "  A guard-qualified count of 0 means the arm is UNREACHABLE - do not implement it, "
                + "and do not read the raw count as work.");

            // ENUMERATE the destination sites. 48 is small enough to read, and a COUNT alone cannot
            // say whether they are one routine's inner loop or scattered across the store - which
            // decides whether this is one behaviour to model or many.
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== the ORCON.D == 3 sites, with the fields that decide what they do ===");
            for (int a = 0; a < ControlStore.WordCount; a++)
            {
                Microword w = new Microword(cs.Hi[a], cs.Lo[a]);
                if (w.OrEnable == 0 || (w.Orcon & 3) != 3) { continue; }
                TestContext.Out.WriteLine(
                    $"  0o{System.Convert.ToString(a, 8),-6} ORCON=0x{w.Orcon:X2} Dest={w.Dest,-4} "
                    + $"AOp={w.AOp,-4} BOp={w.BOp,-3} DT={w.DataType} MemOp={w.MemOp,-3} "
                    + $"Adact={w.Adact} Next=0o{System.Convert.ToString(w.AbsAddr, 8)}");
            }

            Assert.Pass("observational count");
        }

        /// <summary>
        /// Observational raw-decode of the CONTEXT-LOAD routines that install a domain's trap
        /// configuration, to pin which DIT offset each one reads.
        /// </summary>
        /// <remarks>
        /// <para><b>Why</b></para>
        /// <c>MICRO-5800-B30.LABE</c> names EIGHT of them - <c>LOADCT_TOS 011162</c>,
        /// <c>LOADCT_LL 011164</c>, <c>LOADCT_HL 011165</c>, <c>LOADCT_THA 011166</c>,
        /// <c>LOADCT_OTE 011175</c>, <c>LOADCT_CTE 011200</c>, <c>LOADCT_MTE 011203</c>,
        /// <c>LOADCT_TEMM 011206</c> - dispatched from the guarded chain at <c>011025..011044</c>.
        /// <c>CpuND500.LoadDomainStateFromDIT</c> implements only the first FOUR. So the microcode
        /// loads a domain's trap enables on context load and our functional core does not.
        ///
        /// <para><b>What to read from the dump</b></para>
        /// The <c>MARG</c> of each routine's DPA-relative read. <c>DPA = PcbBase + domain*256 +
        /// 0x80</c>, so a field at PCB offset <c>0x80+n</c> is read with <c>MARG = n</c>. Against
        /// the verified layout (standoff section 115) the expected offsets are
        /// <c>ote1 +0x16, ote2 +0x1A, cte1 +0x1E, cte2 +0x22, mte1 +0x26, mte2 +0x2A,
        /// temm1 +0x2E, temm2 +0x32, tha +0x36, tos +0x3C, ll +0x40, hl +0x44</c>.
        ///
        /// <para><b>Read the RAW word, never the rendered listing</b></para>
        /// The <c>.md</c> mis-renders <c>ORCON</c>/<c>MARG</c> - it prints <c>0o15075</c> as
        /// <c>IX*2 ORCON=0x08</c> where the raw <c>MARG</c> is <c>0x48</c>. That is exactly the
        /// field this dump exists to read.
        /// </remarks>
        [Test]
        public void ContextLoad_TrapConfigRoutines_RawDecodeDump()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));

            TestContext.Out.WriteLine("=== dispatch chain (0o11025..0o11045): guarded jumps to each LOADCT_* ===");
            DumpRange(cs, "11025", "11045");

            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== LOADCT_TOS/LL/HL/THA (0o11162..0o11170) - the four we DO implement ===");
            DumpRange(cs, "11162", "11170");

            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== LOADCT_OTE/CTE/MTE/TEMM (0o11175..0o11212) - the four we do NOT ===");
            DumpRange(cs, "11175", "11212");

            Assert.Pass("observational raw-decode dump");
        }

        /// <summary>
        /// Observational raw-decode of the SFILL string-descriptor path, to pin how the real B30
        /// microcode obtains a string operand's element count and base address.
        /// </summary>
        /// <remarks>
        /// <para><b>Why</b></para>
        /// The microword lane fails every one of the 168 <c>STRING_sfill</c> golden vectors, and on
        /// the live swapper it executed a fill of the right LENGTH at the wrong ADDRESS - it used the
        /// descriptor's element count as the base. So the descriptor is not reaching the fill loop.
        /// <para><b>What the manual says (ND-05.022.1)</b></para>
        /// The operand cache carries the descriptor in named parts, addressed by dedicated A-operand
        /// and destination selectors:
        ///  - <c>A,SPEC,OC,DP</c> (160) / <c>D,SPEC,OC,DP</c> (303) - DPA-part of OC.
        ///  - <c>A,SPEC,OC,AD</c> (161) / <c>D,SPEC,OC,AD</c> (304) - NADDR-part of OC.
        ///  - <c>A,SPEC,OC,CO</c> (162) / <c>D,SPEC,OC,CO</c> (305) - control-part of OC.
        /// <c>G,OPSTRD</c> (539) is "get second operand specifier for string instr", and ORCON has
        /// <c>ORA,ALTEN</c> (555) "OR A operand from string SOURCE operand" and <c>ORD,ALTEN</c> (561)
        /// "OR destination from string DEST. operand".
        /// <para><b>What to read from the dump</b></para>
        /// Which of those selectors the SFILL words actually use. In this CPU the OC parts are
        /// currently no-ops on write (OperandRouter D,SPEC cases 35-37, grouped with the unmodelled
        /// diagnostic caches) and absent on read, so any SFILL word using them is losing the
        /// descriptor. Entry labels from MICRO-5800-B30.LABE: SFILLBI 0o1271, SFILLBY 0o1273,
        /// SFILLH 0o1275, SFILLW 0o1277, SFILLD 0o1301; the W body is the SFILLWF_* band 0o7014.
        /// </remarks>
        [Test]
        public void Sfill_StringDescriptorPath_RawDecodeDump()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));

            TestContext.Out.WriteLine("=== SFILL dispatch entries 0o1271..0o1302 (BI/BY/H/W/D) ===");
            DumpConditionRange(cs, "1271", "1302");

            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== SFILLW body band 0o7014..0o7030 ===");
            DumpConditionRange(cs, "7014", "7030");

            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== SFILLBY body band 0o6726..0o6777 (the fully-labelled variant) ===");
            DumpConditionRange(cs, "6726", "6777");

            // The ADDRESS-ARITHMETIC view of the same words. This is the one that matters: the fill
            // store is 0o7026 (MemOp=7) and its address comes from the ADACT at 0o7024, so the AA/AB
            // selectors on these words name the registers holding the descriptor's base and index.
            // DumpConditionRange above deliberately omits AA/AB/MARG/SCAL.
            // BMOVEW path, for the swapper's `w bmove $mem,$mem,$3`. The live trace enters the BMOVEW
            // dispatch at 0o1220, hits the TESTOBJ-38 word at 0o1224, branches to BMOVEWF_F (0o6161),
            // and two words later reaches ILL_OP_SPEC (0o3136) -> DUMMY (0o103, a self-loop hang).
            // Dump the deciding words so the condition that declares the operand illegal is named.
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== BMOVEW dispatch 0o1220..0o1226 (0o1224 = the TESTOBJ 38 branch) ===");
            DumpConditionRange(cs, "1220", "1226");
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== BMOVEWF_FR 0o6154 .. BMOVEWF_FL 0o6170 (F path = 0o6161) ===");
            DumpConditionRange(cs, "6154", "6170");
            // The SAVC2-true branch out of 0o1223 (both operands are memory) - the path the
            // swapper's bmove actually takes once COND,DATOP saves correctly.
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== BMOVEW memory-memory branch 0o6146..0o6153 ===");
            DumpConditionRange(cs, "6146", "6153");
            // CSave on the BMOVEW dispatch words - these are the operand-kind checks whose results
            // the later COND,SAVC1/SAVC2 tests read back.
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== BMOVEW dispatch CSAVE flags ===");
            for (int a = System.Convert.ToInt32("1220", 8); a <= System.Convert.ToInt32("1225", 8); a++)
            {
                Microword w = new Microword(cs.Hi[a], cs.Lo[a]);
                TestContext.Out.WriteLine(
                    $"  0o{System.Convert.ToString(a, 8),-6} TESTOBJ={w.TestObj,-2} CSave={w.CSave} " +
                    $"CondSeq={w.CondSeq} Get={w.Get} Adact={w.Adact} MemOp={w.MemOp}");
            }

            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== ILL_OP_SPEC 0o3136..0o3141 ===");
            DumpConditionRange(cs, "3136", "3141");

            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== SFILL dispatch 0o1271..0o1302 - ADDRESS ARITHMETIC fields ===");
            DumpRange(cs, "1271", "1302");

            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== SFILLW body 0o7014..0o7030 - ADDRESS ARITHMETIC fields ===");
            DumpRange(cs, "7014", "7030");

            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== SFILLBY body 0o6726..0o6777 - ADDRESS ARITHMETIC fields ===");
            DumpRange(cs, "6726", "6777");

            // Every control-store site that touches an operand-cache part, so the descriptor plumbing
            // is identified empirically rather than assumed. A_OP 160/161/162 read DP/NADDR/CONTROL;
            // DEST 303/304/305 write them. DEST is a split field, so use the decoded Dest value.
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== all sites using an OC part (A_OP 160-162 read / Dest 35-37 write) ===");
            int ocSites = 0;
            for (int a = 0; a < cs.Hi.Length; a++)
            {
                Microword w = new Microword(cs.Hi[a], cs.Lo[a]);
                bool readsOc = w.AOp >= 160 && w.AOp <= 162;
                bool writesOc = w.Dest >= 35 && w.Dest <= 37;
                if (!readsOc && !writesOc) { continue; }
                ocSites++;
                if (ocSites <= 60)
                {
                    TestContext.Out.WriteLine(
                        $"  0o{System.Convert.ToString(a, 8),-6} AOp={w.AOp} Dest={w.Dest} " +
                        $"{(readsOc ? "READ-OC" : "")}{(writesOc ? "WRITE-OC" : "")}");
                }
            }
            TestContext.Out.WriteLine($"  total OC-part sites: {ocSites}");

            Assert.Pass("observational raw-decode dump");
        }

        /// <summary>
        /// Observational raw-decode of the CALL/ENTS stack-frame words - to see whether the .md
        /// render hides a READ/indirection on the ENTS new-frame-base computation (AA=1/AB=2 at
        /// 0o663 that should yield newB=[oldB+8]). Read the dumped MemOp/AdArti/AA/AB/MARG.
        /// </summary>
        [Test]
        public void CallEnts_FrameWords_RawDecodeDump()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));

            TestContext.Out.WriteLine("=== CALL (0o644..0o646): D,SC13=old B save; 0o646 TBC,SUBR transfer ===");
            DumpRange(cs, "644", "646");
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== ENTS entry (0o662..0o664) ===");
            DumpRange(cs, "662", "664");
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== ENTS_NEQ0 frame build (0o4171..0o4202): newB base + PREVB/RETA/SP writes ===");
            DumpRange(cs, "4171", "4202");

            Assert.Pass("observational raw-decode dump");
        }

        /// <summary>
        /// Observational raw-decode of MSG_CONMC (continue-after-monitor-call), the MICFU-24 restart
        /// path. Reached when SINTRAN answers a process's MON call and restarts it.
        ///
        /// WHY: running the real swapper through a serviced MON 377B self-announce stops at
        /// <c>Mpc=0o15720</c> (MSG_CONMC_0) with "Test condition TESTOBJ=38 not implemented yet".
        /// TESTOBJ 38 is ABSENT from tools/microcode-5000-def.json, whose table jumps 37 (COND,MFS)
        /// -> 40 (COND,MFO). The ND-500 Micro Program Guide (ND-05.012.01) lists three conditions
        /// the JSON lacks - COND,MFUFO, COND,IDRY (instruction memory ready) and COND,TRAP - but the
        /// guide is an alphabetical glossary and gives no field values. So dump the surrounding
        /// microwords and let the OTHER fields say what the condition is being used for, rather than
        /// picking a mnemonic that merely sounds plausible. [MON restart bring-up 2026-07-25]
        /// </summary>
        [Test]
        public void MsgConmc_RestartPath_RawDecodeDump()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));

            // Label addresses from MICRO-5800-B30.LABE: MSG_CONMC 015676, MSG_CONMC_9 015710,
            // MSG_CONMC_0 015720 (the throwing word), MSG_CONMC_2 015727, MSG_CONMC_3 015732,
            // MSG_CONMC_33 015734, MSG_CONMC_4 015737, MSG_CONMC_5 015750.
            // The MICFU dispatch table itself, decoded from the microwords rather than inferred from
            // the LABE cross-reference lists. MSG_00 is at 0o15224, so the slot for MICFU n is
            // 0o15224 + n and each slot's NEXT address is the handler it dispatches to. This is the
            // direct proof of the MICFU -> handler mapping. [2026-07-25]
            // SMOVE family entry words - the swapper enters SMOVEW @0o1243 and stops at 0o1244 on
            // G,OPSTRD (GET=13). Dump the band to see what the string-operand words actually do.
            TestContext.Out.WriteLine("=== SMOVE entries 0o1235..0o1252 (BI/BY/HW/W/D) ===");
            DumpConditionRange(cs, "1235", "1252");
            TestContext.Out.WriteLine("");

            TestContext.Out.WriteLine("=== MICFU dispatch table (MSG_00 = 0o15224; slot n = 0o15224 + n) ===");
            int tableBase = System.Convert.ToInt32("15224", 8);
            for (int micfu = 0; micfu <= 31 /* 0o37 */; micfu++)
            {
                int slot = tableBase + micfu;
                Microword w = new Microword(cs.Hi[slot], cs.Lo[slot]);
                TestContext.Out.WriteLine(
                    $"  MICFU 0o{System.Convert.ToString(micfu, 8),-3} slot 0o{System.Convert.ToString(slot, 8)} " +
                    $"-> handler 0o{System.Convert.ToString(w.AbsAddr, 8)}");
            }

            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== MSG_CONMC band (0o15676..0o15752); 0o15720 = MSG_CONMC_0 throws on TESTOBJ 38 ===");
            DumpConditionRange(cs, "15676", "15752");

            // Every site that uses TESTOBJ 38 (and its undocumented neighbour 39), so the ROUTINES
            // they live in identify the condition empirically. If the sites cluster in floating-point
            // code it is COND,MFUFO; in trap/interrupt code, COND,TRAP; in instruction-fetch code,
            // COND,IDRY. Cross-reference the addresses against MICRO-5800-B30.LABE.
            for (int probe = 38; probe <= 39; probe++)
            {
                TestContext.Out.WriteLine("");
                TestContext.Out.WriteLine($"=== all control-store sites using TESTOBJ {probe} ===");
                int hits = 0;
                for (int a = 0; a < 16384; a++)
                {
                    Microword w = new Microword(cs.Hi[a], cs.Lo[a]);
                    // Only count words where the condition is actually consumed (CondSeq or CondAlu),
                    // otherwise the TESTOBJ field is don't-care noise.
                    if (w.TestObj != probe || (w.CondSeq == 0 && w.CondAlu == 0))
                    {
                        continue;
                    }
                    hits++;
                    TestContext.Out.WriteLine(
                        $"  0o{System.Convert.ToString(a, 8),-6} CondSeq={w.CondSeq} CondAlu={w.CondAlu} " +
                        $"AOp={w.AOp} BOp={w.BOp} Dest={w.Dest} MemOp={w.MemOp} " +
                        $"Next=0o{System.Convert.ToString(w.AbsAddr, 8)}");
                }
                TestContext.Out.WriteLine($"  -> {hits} site(s)");
            }

            Assert.Pass("observational raw-decode dump");
        }

        /// <summary>
        /// CARVE: the process START chain, so the octobus bridge can enter "load the context
        /// block and execute" WITHOUT re-walking the mailbox.
        /// </summary>
        /// <remarks>
        /// Label file (MICRO-5800-B30.LABE) gives the skeleton; this dump is what turns it into
        /// an entry point we can actually use:
        ///   MSG_00      0o15224   MICFU dispatch table
        ///   MSG_STARTP0 0o15660   from slot 0o15246 (MICFU 22B StartProcessZero)
        ///   MSG_START   0o15671   from slot 0o15247 (MICFU 23B 3START)
        ///   NEWCNTXT    0o14660   from MSG_START1 0o15674, and from MSG_CONMC 0o15676/0o15703
        ///   CNTXTLOAD   0o14742   from NEWCNTXT1 0o14664
        ///   EXECUTE     0o14636   from CNTXTLOAD tail and from 0o15675/0o15717
        ///   GET_CNTXT   0o13370   context-block address helper
        /// NEWCNTXT being the common target of BOTH the start path and the monitor-call restart
        /// path is the load-bearing observation: it is the generation-independent "install this
        /// process context and run" entry, which is exactly what the bridge needs.
        /// </remarks>
        [Test]
        [Explicit("observational carve dump")]
        public void ProcessStartChain_RawDecodeDump()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));
            TestContext.Out.WriteLine("=== MSG_00 dispatch table 0o15224..0o15260 ===");
            DumpRange(cs, "15224", "15260");
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== MSG_STARTP0 0o15660..0o15670 / MSG_START 0o15671..0o15677 ===");
            DumpRange(cs, "15660", "15677");
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== NEWCNTXT 0o14660..0o14672 ===");
            DumpRange(cs, "14660", "14672");
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== CNTXTLOAD 0o14742..0o14766 ===");
            DumpRange(cs, "14742", "14766");
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== EXECUTE 0o14636..0o14652 ===");
            DumpRange(cs, "14636", "14652");
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== GET_CNTXT 0o13370..0o13400 ===");
            DumpRange(cs, "13370", "13400");
            // The pre-dispatch code: what the IDLE poll / message claim leaves in the registers
            // before it falls into MSG_00. Entering the dispatch table directly is only legitimate
            // if this register contract is reproduced, so it has to be read, not assumed.
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== pre-dispatch 0o15200..0o15223 (falls into MSG_00) ===");
            DumpRange(cs, "15200", "15223");
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== IDLE poll 0o24670..0o24723 ===");
            DumpRange(cs, "24670", "24723");
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== MSG_START prologue callee 0o17312..0o17320 ===");
            DumpRange(cs, "17312", "17320");
            // The RESIDENT-TRANSFER handlers: how the microcode consumes the 13B/14B messages
            // that carry the swapper image and its page tables. Reached from MSG_00 slots
            // 0o15237 (MICFU 11 = 13B RESIRD) and 0o15240 (MICFU 12 = 14B RESIWR), which is
            // itself a second confirmation that the dispatch slot is MSG_00 + micfu.
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== MSG_RESIRD 0o15516..0o15533 ===");
            DumpRange(cs, "15516", "15533");
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== MSG_RESIWR 0o15534..0o15563 ===");
            DumpRange(cs, "15534", "15563");
            // MSG_ILLEG - the reject path, and which MICFU slots point at it.
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== MSG_ILLEG 0o15221..0o15223 ===");
            DumpRange(cs, "15221", "15223");
            // THE TWO PATCHED DATA CELLS. ND-05.017.01 Appendix A.1: "A pointer to the start of
            // the context block is patched in location OFFSET (address 20) in the microprogram
            // when loading the control store." The label file confirms both cells and who reads
            // them:
            //   OFFSET   0o20  read from 0o13372 (GET_CNTXT), 0o14672, 0o14746 (CNTXTLOAD), 0o16264
            //   PSTBASE  0o21  read from 0o14567
            // So the context-block address and the physical-segment-table base are not derived by
            // the microcode at all - SINTRAN PATCHES THEM INTO THE CONTROL STORE at load time and
            // the microcode reads them back out of these two words.
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== patched data cells 0o16..0o24 (OFFSET=0o20, PSTBASE=0o21) ===");
            for (int a = System.Convert.ToInt32("16", 8); a <= System.Convert.ToInt32("24", 8); a++)
            {
                Microword w = new Microword(cs.Hi[a], cs.Lo[a]);
                TestContext.Out.WriteLine(
                    $"  0o{System.Convert.ToString(a, 8),-4} LARG=0x{w.Larg:X8} SARG=0x{w.Sarg:X4} "
                    + $"raw hi=0x{w.RawHi:X16} lo=0x{w.RawLo:X16}");
            }
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== readers of OFFSET/PSTBASE ===");
            DumpRange(cs, "13370", "13375");
            DumpRange(cs, "14565", "14571");
            DumpRange(cs, "16262", "16266");
            Assert.Pass("observational carve dump");
        }

        // Decodes and prints the CONDITION/SEQUENCER-relevant fields, for working out what an
        // unimplemented TESTOBJ is actually testing.
        private static void DumpConditionRange(ControlStore cs, string firstOct, string lastOct)
        {
            int first = System.Convert.ToInt32(firstOct, 8);
            int last = System.Convert.ToInt32(lastOct, 8);
            for (int a = first; a <= last; a++)
            {
                Microword w = new Microword(cs.Hi[a], cs.Lo[a]);
                TestContext.Out.WriteLine(
                    $"  0o{System.Convert.ToString(a, 8),-6} " +
                    $"TESTOBJ={w.TestObj,-2} CondSeq={w.CondSeq} CondAlu={w.CondAlu} TBC={w.Tbc} " +
                    $"| AOp={w.AOp} BOp={w.BOp} Dest={w.Dest} DT={w.DataType} " +
                    $"| AdArti={w.AdArti} Adact={w.Adact} MemOp={w.MemOp} " +
                    $"| Next=0o{System.Convert.ToString(w.AbsAddr, 8)}");
            }
        }

        // Decodes and prints the address-arithmetic-relevant fields for each control-store word in
        // [firstOct, lastOct]. MARG is shown both raw and sign-extended (AB,MARG is a signed byte);
        // for AB=1 (AB,MARG) the effective address B-operand is sign-extended MARG and is NOT scaled.
        /// <summary>
        /// TRAP_EN1 @ 0o14012 - where the ND-5000 gets the guest's trap handler table base.
        /// </summary>
        /// <remarks>
        /// OBSERVATIONAL, and it exists to replace a citation with a measurement. The 251KB
        /// message-processing reference says TRAP_EN1 does
        /// <c>SC6 := [DIT+0x36]; SC3 := trapno*4; DPA := SC6 + trapno*4</c>, graded [V] - but the
        /// displacement in that line was read from a rendered listing, and that same file documents
        /// a render bug of exactly this shape one section later: TRAPSET at 0o15075 prints
        /// <c>IX*2 ORCON=0x08</c> where the raw MARG is <c>0x48</c>. A DIT displacement taken from a
        /// listing is therefore the one value not to trust twice, and this decodes it from the raw
        /// store instead.
        /// </remarks>
        [Test]
        public void TrapEn1_HandlerTableBase_RawDecodeDump()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));

            TestContext.Out.WriteLine("=== TRAP_CEN1/TRAP_EN1 -> TRAP_START (0o14006..0o14034) ===");
            DumpRange(cs, "14006", "14034");

            // THE DISPLACEMENT, FROM THE RAW WORD. 0x36 confirmed - the citation was right.
            //
            // But the ADDRESS in that citation is one word off, and that is worth keeping: the DIT
            // read is composed at 0o14011 (AA=2, AB=1, MARG=0x36, AdArti/Adact set) and the memory
            // operation lands at 0o14012 (MemOp=12, Dest=17). Address word first, memory word next
            // - the same one-word separation that runs through this machine.
            // C# has no octal literal, and every value in this file is hex, so the address is hex
            // with the octal named in the comment. Every listing, label file and manual gives these
            // in OCTAL, so an undecorated address would match nothing a reader can look up.
            const int TrapEn1Addr = 0x1809;    // 0o14011
            Microword addr = new Microword(cs.Hi[TrapEn1Addr], cs.Lo[TrapEn1Addr]);
            Assert.Multiple(() =>
            {
                Assert.That(addr.Marg, Is.EqualTo((byte)0x36),
                    "TRAP_EN1's DIT displacement. If this is not 0x36 the handler table base is read "
                    + "from a different DIT field than every write-up says, and the ND-5000 trap "
                    + "path is documented wrong.");
                Assert.That(addr.Aa, Is.EqualTo(2),
                    "AA=2 is the DPA-relative base - a DIT read, not a context-block read");
                Assert.That(addr.Adact, Is.EqualTo(1),
                    "the address must actually be activated, or MARG is inert and 0x36 means nothing");
            });

            // AND THE PART THAT CONTRADICTS A WIDELY-REPEATED CLAIM.
            //
            // "ctx 0x4C-0x58 - which the microcode never reads" is printed by the ND-500 boot
            // harness on every lane. It is derived from CNTXTLOAD's read set, and CNTXTLOAD really
            // does skip those. But CNTXTLOAD is not the only toucher: four consecutive words of
            // this trap path address the context block, all AA=6 (context-relative) -
            //   0o14021 MARG=0x5C  MemOp=0  address only
            //   0o14022 MARG=0x50  MemOp=9  RD,POF   - a READ
            //   0o14023 MARG=0x60  MemOp=2  WR,POF   - a WRITE
            //   0o14024 MARG=0x58  MemOp=9  RD,POF   - a READ
            // so 0x50 and 0x58 ARE read on the B30, just not by the context load. "Not restored at
            // context-load time" and "never read" are different claims and only the first is true.
            // The direction is taken from the MemOp field, not from how the routine looks: reading
            // it as a run of similar words would have called 0o14023 a read.
            const int Ctx50Addr = 0x1812;      // 0o14022
            const int Ctx58Addr = 0x1814;      // 0o14024
            Microword c50 = new Microword(cs.Hi[Ctx50Addr], cs.Lo[Ctx50Addr]);
            Microword c58 = new Microword(cs.Hi[Ctx58Addr], cs.Lo[Ctx58Addr]);
            Assert.Multiple(() =>
            {
                Assert.That(c50.Marg, Is.EqualTo((byte)0x50), "0o14022 reads the context block at 0x50");
                Assert.That(c50.Aa, Is.EqualTo(6), "AA=6 is the context-relative base");
                Assert.That(c58.Marg, Is.EqualTo((byte)0x58), "0o14024 reads the context block at 0x58");
                Assert.That(c58.Aa, Is.EqualTo(6), "AA=6 is the context-relative base");
            });
        }

        /// <summary>
        /// CNTXTSAVE @ 0o14666 - which context-block slots the ND-5000 actually WRITES.
        /// </summary>
        /// <remarks>
        /// OBSERVATIONAL. The question is narrow: which context slots does the real save write,
        /// and which does it leave to somebody else? RetroCore's <c>SaveProcessContextBlock</c>
        /// writes all of 0x48-0x58; if the ND-5000 writes none of them, ours is putting register
        /// values into slots the machine treats as somebody else's to fill.
        /// <para>
        /// The premise this test was written under - "TRAP_GEN1 copies ctx+0x54 and ctx+0x60 into
        /// the stop message as the two status words" - is REFUTED; see the correction note in the
        /// body. The slots matter for the opposite reason: the microcode READS them.
        /// </para>
        /// <para>
        /// Read the MARG column for AA=7 (context-base) words with a memory WRITE.
        /// </para>
        /// </remarks>
        [Test]
        public void CntxtSave_WhichContextSlotsAreWritten_RawDecodeDump()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));

            TestContext.Out.WriteLine("=== CNTXTSAVE (0o14666..0o14741) ===");
            DumpRange(cs, "14666", "14741");

            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== CNTXTLOAD (0o14742..0o15015) - the read set, for comparison ===");
            DumpRange(cs, "14742", "15015");

            // THE WRITE SET, READ OFF THE MEMORY-OP FIELD RATHER THAN THE SHAPE OF THE ROUTINE.
            //
            // MemOp 2 is WR,POF - a WRITE - per this CPU's own decode (CpuND5000UC.cs, the case
            // block naming 2/4/7 as the write ops and 9/11/12/13/14/15 as the reads). Reading the
            // routine as "a run of consecutive slots" would have got the direction right by luck;
            // the field is what actually says it, and the same field showed that one word in
            // TRAP_EN1 which reads like a context READ is in fact a WRITE.
            var written = new System.Collections.Generic.List<byte>();
            int first = System.Convert.ToInt32("14666", 8);
            int last = System.Convert.ToInt32("14741", 8);
            for (int a = first; a <= last; a++)
            {
                Microword w = new Microword(cs.Hi[a], cs.Lo[a]);
                // AA=7 is the context-block base in this routine; Adact must be set or the MARG is
                // inert and the displacement means nothing.
                if (w.Aa == 7 && w.Adact == 1 && w.MemOp == 2)
                    written.Add(w.Marg);
            }

            Assert.That(written, Is.Not.Empty,
                "PARSER BROKEN, not the microcode: no AA=7 write words found in CNTXTSAVE at all. "
                + "The field meanings or the routine bounds have changed - fix this before "
                + "believing anything about which slots are absent.");

            // THE FIVE SLOTS THE REAL SAVE LEAVES ALONE.
            //
            // RetroCore's SaveProcessContextBlock writes PS at 0x48, TOS at 0x4C, LL at 0x50,
            // HL at 0x54 and THA at 0x58. The ND-5000 writes NONE of them, anywhere in the image -
            // see WholeImage_WhoTouchesContextSlots48To58ThroughTheContextBase, which sweeps all
            // 491 AA=7 address words and finds 0 writes and 5 reads.
            //
            // CORRECTION, 2026-08-28. An earlier version of this comment said 0x54's consumer was
            // TRAP_GEN1 (0o13514-0o13517) copying it into the stop message as the first status
            // word. That is FALSE and the decode dump refutes it: TRAP_GEN1's reads are AA=2 at
            // 0x14/0x18/0x1E/0x22 and AA=6 at 0x58/0x5C - different base registers, different
            // displacements. The claim survived because "reads a status word near there" sounded
            // right for a trap routine.
            //
            // What the sweep actually shows is the OPPOSITE direction, and it is a stronger reason
            // not to write these slots: 0x48, 0x54 and 0x58 are INPUTS the microcode consumes.
            // 0o14777 reads 0x48 inside CNTXTLOAD - loading a value the save never wrote - and
            // 0o16031/0o16033 (MSG_UNIX5RE) and 0o16104/0o16106 (MSG_UNIX5REL) read the 0x54/0x58
            // pair while handling a mailbox message. SINTRAN fills those slots; the ND-5000 reads
            // them. Anything we put there is read back by the microcode as if SINTRAN had said it.
            // 0x4C and 0x50 are touched by nothing at all through the context base.
            Assert.Multiple(() =>
            {
                Assert.That(written, Does.Not.Contain((byte)0x48), "CNTXTSAVE does not write ctx+0x48");
                Assert.That(written, Does.Not.Contain((byte)0x4C), "CNTXTSAVE does not write ctx+0x4C");
                Assert.That(written, Does.Not.Contain((byte)0x50), "CNTXTSAVE does not write ctx+0x50");
                Assert.That(written, Does.Not.Contain((byte)0x54),
                    "CNTXTSAVE does not write ctx+0x54 - and MSG_UNIX5RE (0o16031) and "
                    + "MSG_UNIX5REL (0o16104) READ that slot while handling a mailbox message");
                Assert.That(written, Does.Not.Contain((byte)0x58), "CNTXTSAVE does not write ctx+0x58");

                // POSITIVE CONTROL on the same list: slots it certainly DOES write. Without these
                // the assertions above would pass on an empty or mis-parsed set.
                Assert.That(written, Does.Contain((byte)0x04), "CNTXTSAVE writes ctx+0x04");
                Assert.That(written, Does.Contain((byte)0x40), "CNTXTSAVE writes ctx+0x40");
                Assert.That(written, Does.Contain((byte)0x5C), "CNTXTSAVE writes ctx+0x5C");
                Assert.That(written, Does.Contain((byte)0x60), "CNTXTSAVE writes ctx+0x60");
                Assert.That(written, Does.Contain((byte)0x70), "CNTXTSAVE writes ctx+0x70");
            });
        }


        /// <summary>
        /// The same CNTXTSAVE question, asked with EVERY write op and EVERY base register, because
        /// the narrow filter's "does not contain" is only as strong as the filter.
        /// </summary>
        /// <remarks>
        /// <para><b>Why a second test rather than a wider filter in the first</b></para>
        /// The first test answers "which slots does the AA=7 / MemOp=2 write path touch?", which is
        /// the question that produces the readable slot list. This one answers the different and
        /// harder question the FIX depends on: "is there ANY write anywhere in this routine that
        /// lands on 0x48-0x58?" A missing slot in a filtered set is evidence about the filter until
        /// the filter has been shown to be the whole story - the RULE 0b shape, and the reason a
        /// zero result is the most dangerous kind.
        /// <para>
        /// Widened on both axes at once: MemOp 4 and 7 are writes too (CpuND5000UC's own decode names
        /// 2, 4 and 7 as the write ops), and a write through a different AA base would carry the
        /// same displacement while being invisible to an AA=7 filter.
        /// </para>
        /// <para>
        /// If this ever fails, the ND-5000 DOES write one of those slots by some path the narrow
        /// filter cannot see, and the generation gate in <c>SaveProcessContextBlock</c> must be
        /// reconsidered before anything else.
        /// </para>
        /// </remarks>
        [Test]
        public void CntxtSave_NoWriteOfAnyKindLandsOnTheFiveTrapStatusSlots()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));

            int first = System.Convert.ToInt32("14666", 8);   // 0o14666
            int last = System.Convert.ToInt32("14741", 8);    // 0o14741

            // Every write word in the routine, whatever its base register or write op.
            var allWrites = new System.Collections.Generic.List<string>();
            var hits = new System.Collections.Generic.List<string>();
            for (int a = first; a <= last; a++)
            {
                Microword w = new Microword(cs.Hi[a], cs.Lo[a]);
                if (w.Adact != 1)
                    continue;                                  // MARG inert - the displacement means nothing
                if (w.MemOp != 2 && w.MemOp != 4 && w.MemOp != 7)
                    continue;                                  // not a write

                string where = $"0o{System.Convert.ToString(a, 8)} AA={w.Aa} MemOp={w.MemOp} "
                    + $"MARG=0x{w.Marg:X2}";
                allWrites.Add(where);

                if (w.Marg == 0x48 || w.Marg == 0x4C || w.Marg == 0x50
                    || w.Marg == 0x54 || w.Marg == 0x58)
                {
                    hits.Add(where);
                }
            }

            // POSITIVE CONTROL: the widened filter must still find the writes we know are there.
            // Without this, a decode change that made every word look like a non-write would turn
            // this test green while proving nothing at all.
            Assert.That(allWrites, Is.Not.Empty,
                "PARSER BROKEN, not the microcode: the widened filter found NO write words in "
                + "CNTXTSAVE. The MemOp or Adact field decode has changed - fix that before "
                + "believing the absence below.");

            TestContext.Out.WriteLine(
                $"CNTXTSAVE write words found by the WIDENED filter: {allWrites.Count}");
            foreach (string s in allWrites)
                TestContext.Out.WriteLine("  " + s);

            Assert.That(hits, Is.Empty,
                "The ND-5000 CNTXTSAVE writes one of ctx+0x48/0x4C/0x50/0x54/0x58 after all, by a "
                + "path the narrow AA=7/MemOp=2 filter could not see:\n  "
                + string.Join("\n  ", hits)
                + "\n\nRetroCore's SaveProcessContextBlock skips those five slots on the ND-5000 "
                + "generation on the strength of their absence. Re-open that decision.");
        }


        /// <summary>
        /// Which slots does <c>TRAP_GEN1</c> actually touch? The answer refutes what this file
        /// used to claim about it.
        /// </summary>
        /// <remarks>
        /// <para><b>What it was written to check, and what it found</b></para>
        /// The standing claim was that TRAP_GEN1 copies <c>ctx+0x54</c> and <c>ctx+0x60</c> into
        /// the stop message as the two status words, which would make RetroCore's writes to those
        /// slots corrupt every ND-5000 stop record. The dump shows otherwise: TRAP_GEN1's reads are
        /// AA=2 at 0x14/0x18/0x1E/0x22 and AA=6 at 0x58/0x5C - different base registers and, for
        /// the AA=2 ones, different displacements entirely. Nothing here reads a context block
        /// through AA=7.
        /// <para>
        /// The claim was plausible because "a trap routine reads a status word near there" is the
        /// right shape for the wrong reason. Kept as a test rather than deleted, because the next
        /// person will have the same idea and deserves the dump rather than the story.
        /// </para>
        /// <para>
        /// The real reason those slots matter is in
        /// <see cref="WholeImage_WhoTouchesContextSlots48To58ThroughTheContextBase"/>.
        /// </para>
        /// </remarks>
        [Test]
        public void TrapGen1_WhichContextSlotsAreReadIntoTheStopMessage_RawDecodeDump()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));

            TestContext.Out.WriteLine("=== TRAP_GEN1 (0o13514..0o13540) ===");
            DumpRange(cs, "13514", "13540");

            int first = System.Convert.ToInt32("13514", 8);
            int last = System.Convert.ToInt32("13540", 8);

            var reads = new System.Collections.Generic.List<string>();
            for (int a = first; a <= last; a++)
            {
                Microword w = new Microword(cs.Hi[a], cs.Lo[a]);
                if (w.Adact != 1)
                    continue;
                // The read ops, per CpuND5000UC's own MemOp decode.
                if (w.MemOp != 9 && w.MemOp != 11 && w.MemOp != 12
                    && w.MemOp != 13 && w.MemOp != 14 && w.MemOp != 15)
                {
                    continue;
                }
                reads.Add($"0o{System.Convert.ToString(a, 8)} AA={w.Aa} MemOp={w.MemOp} "
                    + $"MARG=0x{w.Marg:X2}");
            }

            TestContext.Out.WriteLine($"TRAP_GEN1 read words: {reads.Count}");
            foreach (string s in reads)
                TestContext.Out.WriteLine("  " + s);

            Assert.That(reads, Is.Not.Empty,
                "PARSER BROKEN, not the microcode: TRAP_GEN1 has no read words at all under this "
                + "decode. Fix the field decode or the routine bounds before reading anything into "
                + "the dump above.");
        }


        /// <summary>
        /// Does ANY microword in the whole B30 image touch context slots 0x48-0x58 through the
        /// context base register?
        /// </summary>
        /// <remarks>
        /// <para><b>Why the whole image and not one routine</b></para>
        /// CNTXTSAVE not writing those five slots is a fact about CNTXTSAVE. RetroCore writes PS,
        /// TOS, LL, HL and THA there, and the question that decides whether that is HARMFUL is not
        /// "does the save write them" but "does anything READ them". A routine-local absence cannot
        /// answer that, and reasoning from it is how a bounded measurement turns into an unbounded
        /// claim.
        /// <para>
        /// AA=7 is the base register CNTXTSAVE (0o14666-0o14741) and CNTXTLOAD (0o14742-0o15015)
        /// use for the context block, so an AA=7 access carrying one of those five displacements is
        /// the shape being hunted. This CANNOT see an access that reaches the same slot through a
        /// different base register - that blind spot is real and is why the result is a dump with a
        /// count, not a bare "nothing found".
        /// </para>
        /// </remarks>
        [Test]
        public void WholeImage_WhoTouchesContextSlots48To58ThroughTheContextBase_RawDecodeDump()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));

            var writes = new System.Collections.Generic.List<string>();
            var reads = new System.Collections.Generic.List<string>();
            int aa7Total = 0;

            for (int a = 0; a < cs.Hi.Length; a++)
            {
                Microword w = new Microword(cs.Hi[a], cs.Lo[a]);
                if (w.Aa != 7 || w.Adact != 1)
                    continue;

                aa7Total++;

                if (w.Marg != 0x48 && w.Marg != 0x4C && w.Marg != 0x50
                    && w.Marg != 0x54 && w.Marg != 0x58)
                {
                    continue;
                }

                string where = $"0o{System.Convert.ToString(a, 8)} MARG=0x{w.Marg:X2} "
                    + $"MemOp={w.MemOp} SCAL={w.Scal} Dest={w.Dest}";

                if (w.MemOp == 2 || w.MemOp == 4 || w.MemOp == 7)
                    writes.Add(where);
                else if (w.MemOp == 9 || w.MemOp == 11 || w.MemOp == 12
                    || w.MemOp == 13 || w.MemOp == 14 || w.MemOp == 15)
                {
                    reads.Add(where);
                }
            }

            // POSITIVE CONTROL: the sweep must find AA=7 address words at all. A decode change that
            // made every word look like AA!=7 would otherwise report a confident, meaningless zero -
            // the most dangerous result an instrument can produce.
            Assert.That(aa7Total, Is.GreaterThan(0),
                "PARSER BROKEN, not the microcode: no AA=7 address words anywhere in the image. "
                + "Fix the field decode before reading anything into the counts below.");

            TestContext.Out.WriteLine($"AA=7 address words in the whole image: {aa7Total}");
            TestContext.Out.WriteLine($"of which WRITE one of ctx+0x48..0x58: {writes.Count}");
            foreach (string s in writes)
                TestContext.Out.WriteLine("  W " + s);
            TestContext.Out.WriteLine($"of which READ one of ctx+0x48..0x58: {reads.Count}");
            foreach (string s in reads)
                TestContext.Out.WriteLine("  R " + s);
        }

        /// <summary>
        /// The COMPLETE context-block slot map: every AA=7 access inside CNTXTSAVE and CNTXTLOAD,
        /// in address order, with its displacement, direction, data source and destination.
        /// </summary>
        /// <remarks>
        /// <para><b>The question</b></para>
        /// Where does an ND-5000 context block keep TOS? Our
        /// <c>LoadProcessContextBlock</c> reads it from <c>ctx+0x4C</c> and our
        /// <c>SaveProcessContextBlock</c> deliberately does not write it, on the strength of
        /// WholeImage_WhoTouchesContextSlots48To58ThroughTheContextBase, whose finding was
        /// "0x4C and 0x50 are touched by nothing at all through the context base". If NOTHING
        /// touches 0x4C, then our LOAD of it is a read the machine never performs - and it
        /// overwrites TOS with whatever SINTRAN left in an unused slot on every context switch.
        /// <para>
        /// That matters far beyond a stale register. cpu-stat sets its own TOS with a <c>tos:=</c>
        /// after MON 422B GSWSP, then page-faults, and comes back with TOS=0. GETB reads its
        /// buddy-heap freelist head at <c>TOS+12</c>, so a zeroed TOS makes the allocator read
        /// address 12 and hand back a garbage pointer - measured: 0x0000000A - which the runtime
        /// then stores through, landing a halfword on the caller's stack frame and corrupting the
        /// frame base that ENTS reads.
        /// </para>
        /// <para><b>Why a dump and not an assertion</b></para>
        /// CNTXTSAVE writes 0x6C and 0x70, which we write nothing to and which are marked [OPEN] -
        /// "what the machine puts in them is not carved, and inventing a value is worse than
        /// leaving a slot untouched". TOS may simply live there. Asserting a guess would bake it
        /// in; printing the whole map lets the answer be read off the microcode. The only
        /// assertion is a POSITIVE CONTROL, because a sweep that finds nothing because its filter
        /// is wrong prints exactly like a machine that does nothing.
        /// </para>
        /// </remarks>
        [Test]
        public void CntxtSaveAndLoad_CompleteContextSlotMap_RawDecodeDump()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));

            int saveFirst = System.Convert.ToInt32("14666", 8);
            int saveLast = System.Convert.ToInt32("14741", 8);
            int loadFirst = System.Convert.ToInt32("14742", 8);
            int loadLast = System.Convert.ToInt32("15015", 8);

            int accesses = 0;
            accesses += DumpContextSlots(cs, "CNTXTSAVE", saveFirst, saveLast);
            accesses += DumpContextSlots(cs, "CNTXTLOAD", loadFirst, loadLast);

            Assert.That(accesses, Is.GreaterThan(0),
                "PARSER BROKEN, not the microcode: no AA=7 context accesses found in either "
                + "routine. Fix the field decode before reading anything into the dump.");
        }

        /// <summary>
        /// Prints every AA=7 (context-base) access in one microcode routine and returns the count.
        /// </summary>
        /// <param name="cs">The loaded control store.</param>
        /// <param name="name">Routine name, for the heading.</param>
        /// <param name="first">First control-store address, decimal.</param>
        /// <param name="last">Last control-store address, decimal.</param>
        /// <returns>How many AA=7 accesses were printed.</returns>
        private static int DumpContextSlots(ControlStore cs, string name, int first, int last)
        {
            TestContext.Out.WriteLine($"----- {name} 0o{System.Convert.ToString(first, 8)}"
                + $"..0o{System.Convert.ToString(last, 8)}: every AA=7 access -----");
            int n = 0;
            for (int a = first; a <= last; a++)
            {
                Microword w = new Microword(cs.Hi[a], cs.Lo[a]);
                if (w.Aa != 7 || w.Adact != 1)
                    continue;

                // MemOp 2/4/7 are the write ops (CpuND5000UC's own decode); 9 and 11-15 are reads.
                string dir = (w.MemOp == 2 || w.MemOp == 4 || w.MemOp == 7) ? "WRITE"
                    : (w.MemOp == 9 || (w.MemOp >= 11 && w.MemOp <= 15)) ? "read "
                    : "  ?  ";
                TestContext.Out.WriteLine(
                    $"  0o{System.Convert.ToString(a, 8),-6} MARG=0x{w.Marg:X2} {dir} "
                    + $"MemOp={w.MemOp,-2} Dest={w.Dest,-3} AOp={w.AOp,-3} BOp={w.BOp,-3} "
                    + $"SCAL={w.Scal} ORCON=0x{w.Orcon:X2} DT={w.DataType}");
                n++;
            }
            TestContext.Out.WriteLine($"  ({n} AA=7 accesses in {name})");
            return n;
        }

        /// <summary>
        /// Raw decode of the tails of CNTXTSAVE and CNTXTLOAD, where the two slots we neither
        /// save nor restore - <c>ctx+0x6C</c> and <c>ctx+0x70</c> - are written and read.
        /// </summary>
        /// <remarks>
        /// The AA=7 slot map shows the save moving a register into 0x6C/0x70 and the load moving
        /// 0x70 back out, but it names only the microword's A-operand and destination CODES, and
        /// those are staging registers - ctx+0x04 is written from AOp=42 and read into Dest=10,
        /// which is a scratch register, not L. So the slot map cannot say WHICH architectural
        /// register these two slots carry; only the surrounding words can, by showing what feeds
        /// the staging register before the write and what consumes it after the read.
        /// <para>
        /// This is a DUMP on purpose. Naming the register from the code numbers alone would be the
        /// same move that produced "0x54's consumer is TRAP_GEN1" - a claim that sounded right for
        /// the routine it was in and was refuted by the decode.
        /// </para>
        /// </remarks>
        [Test]
        public void CntxtSaveAndLoad_Slots6CAnd70_SurroundingWords_RawDecodeDump()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));

            TestContext.Out.WriteLine("----- CNTXTSAVE tail 0o14722..0o14741 -----");
            DumpRange(cs, "14722", "14741");
            TestContext.Out.WriteLine("----- CNTXTLOAD tail 0o15000..0o15015 -----");
            DumpRange(cs, "15000", "15015");

            Assert.Pass("Dump only - read the words, do not assert a register name from codes.");
        }

        private static void DumpRange(ControlStore cs, string firstOct, string lastOct)
        {
            int first = System.Convert.ToInt32(firstOct, 8);
            int last = System.Convert.ToInt32(lastOct, 8);
            for (int a = first; a <= last; a++)
            {
                Microword w = new Microword(cs.Hi[a], cs.Lo[a]);
                sbyte margSigned = (sbyte)w.Marg;
                TestContext.Out.WriteLine(
                    $"  0o{System.Convert.ToString(a, 8),-6} " +
                    $"AA={w.Aa} AB={w.Ab} MARG=0x{w.Marg:X2}({margSigned}) SCAL={w.Scal} ORCON=0x{w.Orcon:X2} " +
                    $"| AOp={w.AOp} BOp={w.BOp} Dest={w.Dest} DT={w.DataType} " +
                    $"| AdArti={w.AdArti} Adact={w.Adact} MemOp={w.MemOp} EaSave={w.EaSave} " +
                    $"| ALU T={w.AluTrueOp}/c{w.AluTrueCarry} F={w.AluFalseOp}/c{w.AluFalseCarry} CondAlu={w.CondAlu} Exuc={w.Exuc} OrEn={w.OrEnable} Status={w.Status} Ixc={w.IxcIncr} LcDecr={w.LcDecr} Larg=0x{w.Larg:X} Sarg=0x{w.Sarg:X} " +
                    $"| TESTOBJ={w.TestObj} CondSeq={w.CondSeq} InvSeq={w.InvSeq} CSave={w.CSave} SeqT={w.SeqTrueType}/{w.SeqTrueStack} SeqF={w.SeqFalseType}/{w.SeqFalseStack} Abr={w.Abr} Tbc={w.Tbc} Get={w.Get} " +
                    $"| Next=0o{System.Convert.ToString(w.AbsAddr, 8)}");
            }
        }

        /// <summary>
        /// The split memory op code must recombine as <c>(bit 41 &lt;&lt; 3) | bits 34-32</c>.
        /// </summary>
        [Test]
        public void MemOp_SplitField_Recombines()
        {
            // Synthetic word: only bit 41 and bits 34-32 = 0b101 set -> MemOp = 0b1101 = 13.
            ulong hi = 0;
            ulong lo = (1UL << 41) | (0b101UL << 32);
            Microword w = new Microword(hi, lo);
            Assert.That(w.MemOp, Is.EqualTo((byte)0b1101));

            // And without bit 41: MemOp = 0b0101.
            Microword w2 = new Microword(0, 0b101UL << 32);
            Assert.That(w2.MemOp, Is.EqualTo((byte)0b0101));
        }

        /// <summary>
        /// SEQ_FALSE straddles the 63/64 boundary: its type field takes bit 64 from the high
        /// half and bit 63 from the low half.
        /// </summary>
        [Test]
        public void SeqFalse_StraddlingBoundary_Decodes()
        {
            // Set bit 64 (hi bit 0) and bit 63 (lo bit 63): SEQ_FALSE_TYPE (64-63) = 0b11.
            Microword w = new Microword(1UL, 1UL << 63);
            Assert.That(w.SeqFalseType, Is.EqualTo((byte)0b11));
            Assert.That(w.SeqFalseStack, Is.EqualTo((byte)0));
        }

        /// <summary>
        /// The cache must decode the initial contents and re-decode on control-store writes
        /// (the LOCSD path), including the full-image load.
        /// </summary>
        [Test]
        public void Cache_WriteThrough_RedecodesOnWrite()
        {
            ControlStore cs = new ControlStore();
            MicrowordCache cache = new MicrowordCache(cs);
            Assert.That(cache.Words[7].RawLo, Is.EqualTo(0UL), "store starts empty");

            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));
            Assert.That(cache.Words[7].Larg, Is.EqualTo(0x00070038U), "bulk load re-decoded");

            cs.WriteWord(7, 0, 0x1234);
            Assert.That(cache.Words[7].Sarg, Is.EqualTo((ushort)0x1234), "single write re-decoded");
            Assert.That(cache.Words[7].RawHi, Is.EqualTo(0UL));
        }
    }
}
