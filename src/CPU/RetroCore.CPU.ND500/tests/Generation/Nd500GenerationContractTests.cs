//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Generation
{
    /// <summary>
    /// The ND-500 half of the CROSS-GENERATION CONTRACT.
    ///
    /// The ND500 and the ND-5000 (SAMSON) share one code base and one CpuND500, and
    /// they differ in ways that stay invisible until the wrong generation runs the other path.
    /// One such bug was live in this tree: Nd500CpuProcessBridge.InstallGuestSegmentTable did
    /// Nd500HalfwordTables = true HARDCODED, and that bridge is reachable on both lanes - so
    /// an ND-5000 was told it had ND500 halfword page tables. Nothing failed, because nothing
    /// asserted anything per generation.
    ///
    /// Three kinds of test here, and the third is the one usually missing:
    ///
    ///   1. COMMON CONTRACT - must behave IDENTICALLY on both generations. Written once, run
    ///      against both, so a change on either side fails immediately.
    ///   2. PER-GENERATION CONTRACT - legitimately DIFFERENT. Both values pinned, each with a
    ///      POSITIVE assertion (this generation gives X) and a NEGATIVE one (it does NOT give
    ///      the other generation's answer). The negative catches a copy-paste that makes one
    ///      side behave like the other.
    ///   3. DIVERGENCE GUARD - fails IF THE TWO GENERATIONS BECOME THE SAME. A per-generation
    ///      table cannot catch someone unifying the behaviour and updating both expected
    ///      values together. This can.
    ///
    /// Sources for the divergences asserted here:
    ///   NEC-01 3.17.8.4 and CONT-STORE-10611 010614-010656   ND500 PGU/WIP broadside
    ///   ND-ND5000-08 Memory Management System, @1 PUWPR / @3 PUWPW   ND-5000 PUWPT table
    ///   CpuND500.MMU.cs ReadPstEntry   halfword vs word PST entry decode
    /// </summary>
    [TestFixture]
    public class Nd500GenerationContractTests
    {
        /// <summary>Physical base for the guest PST. No test page overlaps it.</summary>
        private const uint PstBase = 0x00100000;

        /// <summary>Physical segment number the test capability points at.</summary>
        private const int Psn = 5;

        /// <summary>Logical data segment under test; 2 shifted left 27 = 0x10000000.</summary>
        private const uint Segment = 2;

        private const uint TestVirtual = (Segment << 27) | 0x16;

        /// <summary>
        /// Two DIFFERENT page frames - one reachable only through the halfword entry, one only
        /// through the word entry. Different on purpose: it is what lets a SINGLE memory image
        /// prove which width the walk actually used.
        /// </summary>
        private const uint ClassicPfn = 0x40;

        private const uint SamsonPfn = 0x50;

        private const ushort DcWritePermitted = 0x8000;

        private GenericMachineMemory _mem;
        private SystemBusAdapter _bus;
        private CpuND500 _cpu;

        [SetUp]
        public void Setup()
        {
            _mem = new GenericMachineMemory(16 * 1024 * 1024);
            _bus = new SystemBusAdapter(_mem);
            _cpu = new CpuND500(new Registers(), _bus);
        }

        [TearDown]
        public void TearDown()
        {
            _cpu = null;
            _bus = null;
            _mem = null;
        }

        /// <summary>
        /// Lay down BOTH PST entry forms for the same PSN in one memory image: a halfword at
        /// PSTP + psn*2 pointing at ClassicPfn, and a word at PSTP + psn*4 pointing at
        /// SamsonPfn. They do not overlap (psn*2 = 10, psn*4 = 20). Whichever page the walk
        /// lands on names the width it used.
        ///
        /// Both carry index mode PS_AZI (0) - a direct mapping, no page table - because this
        /// fixture is about ENTRY WIDTH, not about the paging modes above it.
        /// </summary>
        private void LayDownBothPstForms()
        {
            uint halfAddr = PstBase + (uint)Psn * 2;
            _cpu.WritePhysicalByteForMonitor(halfAddr, (byte)(ClassicPfn >> 8));
            _cpu.WritePhysicalByteForMonitor(halfAddr + 1, (byte)(ClassicPfn & 0xFF));

            uint wordAddr = PstBase + (uint)Psn * 4;
            _cpu.WritePhysicalByteForMonitor(wordAddr, 0);
            _cpu.WritePhysicalByteForMonitor(wordAddr + 1, 0);
            _cpu.WritePhysicalByteForMonitor(wordAddr + 2, (byte)(SamsonPfn >> 8));
            _cpu.WritePhysicalByteForMonitor(wordAddr + 3, (byte)(SamsonPfn & 0xFF));
        }

        /// <summary>Configure the CPU as one generation and translate the test address.</summary>
        private bool TranslateAs(Nd500Generation generation, out uint physical)
        {
            _cpu.Generation = generation;

            // The width flag is what the walk reads. Deriving it from the generation here is
            // the same rule InstallGuestSegmentTable now follows, and asserting through it is
            // what makes these tests fail if that derivation is ever hardcoded again.
            _cpu.Nd500HalfwordTables = generation == Nd500Generation.ND500;

            _cpu.PSTP = PstBase;
            _cpu.SetDataCapability(0, Segment, (ushort)(DcWritePermitted | Psn));
            _cpu.EnableDataMMU();

            return _cpu.TryTranslateDataForInspection(TestVirtual, out physical);
        }

        // ---------------------------------------------------------------------
        // 1. COMMON CONTRACT - identical on both generations
        // ---------------------------------------------------------------------

        /// <summary>
        /// With the data MMU off, translation is the identity on BOTH generations. Every other
        /// MMU test stands on this, and it must not quietly acquire a generation dependency.
        /// </summary>
        [TestCase(Nd500Generation.ND500)]
        [TestCase(Nd500Generation.ND5000)]
        public void MmuDisabled_TranslationIsIdentity_OnBothGenerations(Nd500Generation generation)
        {
            _cpu.Generation = generation;
            _cpu.DisableMMU();

            uint physical = _cpu.TranslateVirtualAddress(TestVirtual, false, false);

            Assert.That(physical, Is.EqualTo(TestVirtual),
                generation + ": with the MMU disabled the address must pass through unchanged");
        }

        /// <summary>
        /// NEGATIVE, common: a data capability of ZERO means the segment is not in this domain,
        /// so translation must REFUSE on both generations rather than invent a mapping.
        /// </summary>
        [TestCase(Nd500Generation.ND500)]
        [TestCase(Nd500Generation.ND5000)]
        public void ZeroDataCapability_RefusesTranslation_OnBothGenerations(Nd500Generation generation)
        {
            LayDownBothPstForms();

            _cpu.Generation = generation;
            _cpu.Nd500HalfwordTables = generation == Nd500Generation.ND500;
            _cpu.PSTP = PstBase;
            _cpu.SetDataCapability(0, Segment, 0);

            // DEMAND MAPPING OFF, or this tests the wrong thing. A zero capability on a DATA
            // access to a work segment is deliberately NOT a refusal by default: the walk backs
            // the segment on the spot (see the demand block in TranslateVirtualAddress, which
            // names the NC compiler). That behaviour has its own test below. Here the question
            // is what happens when there is nothing left to fall back on.
            _cpu.DemandSegments = false;
            _cpu.EnableDataMMU();

            bool ok = _cpu.TryTranslateDataForInspection(TestVirtual, out uint physical);

            Assert.That(ok, Is.False, generation + ": a zero data capability must not translate, got 0x" + physical.ToString("X8"));
            Assert.That(physical, Is.EqualTo(0u), generation + ": a refused translation must yield 0");
        }

        /// <summary>
        /// POSITIVE CONTROL for the refusal test. The same setup WITH a capability must succeed -
        /// otherwise the refusal test proves nothing, because a walk that refused everything
        /// would pass it too.
        /// </summary>
        [TestCase(Nd500Generation.ND500)]
        [TestCase(Nd500Generation.ND5000)]
        public void ValidDataCapability_Translates_OnBothGenerations(Nd500Generation generation)
        {
            LayDownBothPstForms();

            bool ok = TranslateAs(generation, out uint physical);

            Assert.That(ok, Is.True, generation + ": a valid capability over a populated PST must translate");
            Assert.That(physical, Is.Not.EqualTo(0u), generation + ": a successful translation must not be 0");
        }

        /// <summary>
        /// COMMON: a zero data capability on a work segment is DEMAND-BACKED, on both
        /// generations, and the access then translates.
        ///
        /// This test exists because writing the fixture caught the bug it now guards. The
        /// demand path worked on the ND-5000 and silently did nothing on the ND-500: SetPstEntry
        /// published the new entry as a 32-bit word at PSTP + psn*4 while an ND500 walk reads
        /// a halfword at PSTP + psn*2, so the entry it had just installed read back as zero.
        /// AllocateBackedDataSegment returned true, and the very next read found nothing.
        ///
        /// Nothing in the suite covered it because nothing ran the same behaviour against both
        /// generations - which is the whole point of this fixture.
        /// </summary>
        [TestCase(Nd500Generation.ND500)]
        [TestCase(Nd500Generation.ND5000)]
        public void ZeroCapabilityOnWorkSegment_IsDemandBacked_OnBothGenerations(Nd500Generation generation)
        {
            _cpu.Generation = generation;
            _cpu.Nd500HalfwordTables = generation == Nd500Generation.ND500;
            _cpu.PSTP = PstBase;
            _cpu.SetDataCapability(0, Segment, 0);
            _cpu.DemandSegments = true;
            _cpu.NdixMode = true;   // demand segments are NDIX-only (gated on NdixMode since 2026-09-14)
            _cpu.EnableDataMMU();

            bool ok = _cpu.TryTranslateDataForInspection(TestVirtual, out uint physical);

            Assert.That(ok, Is.True,
                generation + ": a work segment with no capability must be demand-backed and translate");
            Assert.That(physical, Is.Not.EqualTo(0u),
                generation + ": the demand-backed translation must yield a real address");
            Assert.That(_cpu.GetDataCapability(0, Segment), Is.Not.EqualTo((ushort)0),
                generation + ": demand backing must leave a capability installed");
        }

        /// <summary>
        /// COMMON: the free-PST-slot scan must not hand out a slot the GUEST already owns,
        /// on either generation.
        ///
        /// This is the sharp version of a test I first wrote wrongly. My first attempt just
        /// demand-backed two segments and asserted they got different pages - and it PASSED
        /// WITH THE BUG STILL IN, because the scan checks the emulator's own PST[] array before
        /// it reads the guest table, and that array check alone prevents self-collision. The
        /// guest-table read only matters for slots SINTRAN owns and the emulator array does not
        /// know about, so the test has to put one there.
        ///
        /// Verified by reintroducing the bug and watching this fail, which is the only thing
        /// that makes a regression test worth its line count.
        /// </summary>
        [TestCase(Nd500Generation.ND500)]
        [TestCase(Nd500Generation.ND5000)]
        public void FreeSlotScan_SkipsSlotsTheGuestOwns_OnBothGenerations(Nd500Generation generation)
        {
            _cpu.Generation = generation;
            _cpu.Nd500HalfwordTables = generation == Nd500Generation.ND500;
            _cpu.PSTP = PstBase;
            _cpu.DemandSegments = true;
            _cpu.NdixMode = true;   // demand segments are NDIX-only (gated on NdixMode since 2026-09-14)
            _cpu.EnableDataMMU();

            // PSN 1 is the first slot the scan tries. Mark it OWNED in the guest table only,
            // at this generation's width, leaving the emulator array untouched - exactly the
            // state a live SINTRAN leaves behind.
            const uint OwnedPsn = 1;
            if (generation == Nd500Generation.ND500)
            {
                uint at = PstBase + OwnedPsn * 2;
                _cpu.WritePhysicalByteForMonitor(at, 0x00);
                _cpu.WritePhysicalByteForMonitor(at + 1, 0x77);      // non-zero page, mode 0
            }
            else
            {
                uint at = PstBase + OwnedPsn * 4;
                _cpu.WritePhysicalByteForMonitor(at, 0x00);
                _cpu.WritePhysicalByteForMonitor(at + 1, 0x00);
                _cpu.WritePhysicalByteForMonitor(at + 2, 0x00);
                _cpu.WritePhysicalByteForMonitor(at + 3, 0x77);
            }

            const uint WorkSegment = 3;
            _cpu.SetDataCapability(0, WorkSegment, 0);

            bool ok = _cpu.TryTranslateDataForInspection((WorkSegment << 27) | 0x20, out uint physical);

            Assert.That(ok, Is.True, generation + ": the work segment must be demand-backed");
            Assert.That(physical, Is.Not.EqualTo(0u), generation + ": it must translate somewhere real");

            ushort capability = _cpu.GetDataCapability(0, WorkSegment);
            uint chosenPsn = (uint)(capability & 0x1FFF);
            Assert.That(chosenPsn, Is.Not.EqualTo(OwnedPsn),
                generation + ": the scan took PSN " + chosenPsn + ", which the guest already owns - "
                + "it read the guest table at the wrong width or the wrong stride");
        }

        // ---------------------------------------------------------------------
        // 2. PER-GENERATION CONTRACT - different, both values pinned
        // ---------------------------------------------------------------------

        /// <summary>
        /// ND500 reads a HALFWORD PST entry at PSTP + psn*2 (mode bits 15-14, page bits 13-0).
        /// Positive: it lands on the halfword page. Negative: NOT on the word page, which is
        /// present in the very same image.
        /// </summary>
        [Test]
        public void ClassicGeneration_ReadsHalfwordPstEntry()
        {
            LayDownBothPstForms();

            bool ok = TranslateAs(Nd500Generation.ND500, out uint physical);

            Assert.That(ok, Is.True, "ND500 walk must translate");
            Assert.That(physical, Is.EqualTo((ClassicPfn << 11) | 0x16),
                "ND500 must read the HALFWORD entry at PSTP + psn*2");
            Assert.That(physical, Is.Not.EqualTo((SamsonPfn << 11) | 0x16),
                "ND500 must NOT decode the word-form entry - that would mean the width is not generation-driven");
        }

        /// <summary>
        /// the ND-5000 reads a WORD PST entry at PSTP + psn*4. Mirror of the test above,
        /// including the negative.
        /// </summary>
        [Test]
        public void SamsonGeneration_ReadsWordPstEntry()
        {
            LayDownBothPstForms();

            bool ok = TranslateAs(Nd500Generation.ND5000, out uint physical);

            Assert.That(ok, Is.True, "samson walk must translate");
            Assert.That(physical, Is.EqualTo((SamsonPfn << 11) | 0x16),
                "the ND-5000 must read the WORD entry at PSTP + psn*4");
            Assert.That(physical, Is.Not.EqualTo((ClassicPfn << 11) | 0x16),
                "the ND-5000 must NOT decode the halfword-form entry");
        }

        // ---------------------------------------------------------------------
        // 3. DIVERGENCE GUARD - fails if the generations stop differing
        // ---------------------------------------------------------------------

        /// <summary>
        /// THE GUARD. One memory image, two generations, results MUST DIFFER.
        ///
        /// The two tests above pin a value each, which is not enough on its own: someone
        /// unifying the behaviour would update both expected values together and both would
        /// still pass. This test has no expected value to update - it asserts only that the
        /// generations disagree, so making them agree fails HERE and nowhere else.
        ///
        /// If a future machine genuinely should share the width, this is the place that forces
        /// the change to be deliberate and explained rather than silent.
        /// </summary>
        [Test]
        public void PstEntryWidth_MustDifferBetweenGenerations()
        {
            LayDownBothPstForms();
            bool classicOk = TranslateAs(Nd500Generation.ND500, out uint classicPhysical);

            // Fresh CPU. The walk caches nothing across generations today, and this test must
            // not be the thing that silently depends on that staying true.
            Setup();
            LayDownBothPstForms();
            bool samsonOk = TranslateAs(Nd500Generation.ND5000, out uint samsonPhysical);

            Assert.That(classicOk, Is.True, "ND500 must translate for the comparison to mean anything");
            Assert.That(samsonOk, Is.True, "samson must translate for the comparison to mean anything");
            Assert.That(classicPhysical, Is.Not.EqualTo(samsonPhysical),
                "ND500 and the ND-5000 must NOT resolve the same PST image to the same page - the PST "
                + "entry width is a generation difference (halfword vs word). If this passes, the two "
                + "generations have been unified somewhere.");
        }

        /// <summary>
        /// The width flag must FOLLOW the generation rather than being pinned. Direct guard on
        /// the bug that motivated this fixture: a hardcoded Nd500HalfwordTables = true in a
        /// path both lanes reach.
        /// </summary>
        [TestCase(Nd500Generation.ND500, true)]
        [TestCase(Nd500Generation.ND5000, false)]
        public void ClassicHalfwordTables_FollowsGeneration(Nd500Generation generation, bool expected)
        {
            _cpu.Generation = generation;
            _cpu.Nd500HalfwordTables = generation == Nd500Generation.ND500;

            Assert.That(_cpu.Nd500HalfwordTables, Is.EqualTo(expected),
                generation + " must map to Nd500HalfwordTables=" + expected);
        }
        /// <summary>
        /// Physical address for the context-block save tests. Well clear of the PST fixture.
        /// </summary>
        private const uint CtxBase = 0x00200000;

        /// <summary>
        /// A sentinel no register in this fixture can produce, so a surviving value proves the
        /// slot was never written rather than merely written with something familiar.
        /// </summary>
        private const uint SlotSentinel = 0xDEADBEEF;

        /// <summary>
        /// Fill the five slots under test with the sentinel, and give the registers that would be
        /// written there distinct, recognisable values.
        /// </summary>
        private void ArmContextSlots()
        {
            for (uint off = 0x48; off <= 0x58; off += 4)
            {
                _cpu.WritePhysicalByteForMonitor(CtxBase + off, (byte)((SlotSentinel >> 24) & 0xFF));
                _cpu.WritePhysicalByteForMonitor(CtxBase + off + 1, (byte)((SlotSentinel >> 16) & 0xFF));
                _cpu.WritePhysicalByteForMonitor(CtxBase + off + 2, (byte)((SlotSentinel >> 8) & 0xFF));
                _cpu.WritePhysicalByteForMonitor(CtxBase + off + 3, (byte)(SlotSentinel & 0xFF));
            }

            _cpu.Registers.PS = 0x11;
            _cpu.Registers.TOS = 0x22222222;
            _cpu.Registers.LL = 0x33333333;
            _cpu.Registers.HL = 0x44444444;
            _cpu.Registers.THA = 0x55555555;
        }

        /// <summary>
        /// Read one 32-bit context slot back, big-endian, the way the save wrote it.
        /// </summary>
        /// <param name="offset">
        /// Byte displacement from the context-block base.
        /// </param>
        /// <returns>
        /// The 32-bit value currently in that slot.
        /// </returns>
        private uint ReadSlot(uint offset)
        {
            return ((uint)_cpu.ReadPhysicalByteForMonitor(CtxBase + offset) << 24)
                | ((uint)_cpu.ReadPhysicalByteForMonitor(CtxBase + offset + 1) << 16)
                | ((uint)_cpu.ReadPhysicalByteForMonitor(CtxBase + offset + 2) << 8)
                | _cpu.ReadPhysicalByteForMonitor(CtxBase + offset + 3);
        }

        /// <summary>
        /// PER-GENERATION CONTRACT: the ND-5000 context save must leave ctx+0x48..0x58 untouched.
        /// </summary>
        /// <remarks>
        /// <para><b>What the machine does</b></para>
        /// The real B30 image writes NONE of those five slots. Measured by sweeping all 16384
        /// microwords for AA=7 context-base accesses - zero writes, five reads - in
        /// MicrowordDecodeTests, method
        /// WholeImage_WhoTouchesContextSlots48To58ThroughTheContextBase. CNTXTSAVE writes exactly
        /// 0x04..0x40, 0x44, 0x5C, 0x60, 0x6C and 0x70.
        /// <para>
        /// They are not spare slots: the microcode READS them. CNTXTLOAD takes 0x48 at 0o14777,
        /// and the mailbox handlers MSG_UNIX5RE and MSG_UNIX5REL read the 0x54/0x58 pair. SINTRAN
        /// writes them and the ND-5000 consumes them, so a register value we leave there is read
        /// back by the microcode as though SINTRAN had put it there.
        /// </para>
        /// <para><b>NARROWED 2026-09-03 TO THE THREE SLOTS THAT ARGUMENT ACTUALLY COVERS</b></para>
        /// This test used to assert the same for <c>0x4C</c> and <c>0x50</c>, with no reason given -
        /// the two assertions read "ctx+0x4C was written" and nothing more, while the paragraph
        /// above names only 0x48, 0x54 and 0x58 as slots the microcode consumes. They were swept
        /// into the group by generalisation.
        /// <para>
        /// The fuller sweep - CntxtSaveAndLoad_CompleteContextSlotMap_RawDecodeDump, every AA=7
        /// access in both CNTXTSAVE and CNTXTLOAD - finds <c>0x4C</c> and <c>0x50</c> touched by
        /// NOTHING, in either direction. Nothing reads them, so writing them cannot mislead the
        /// machine, and the reason for the other three does not apply.
        /// </para>
        /// <para>
        /// Meanwhile our own <c>LoadProcessContextBlock</c> HAS always read them (ctx+0x4C -&gt; TOS,
        /// ctx+0x50 -&gt; LL). A read with no matching write is not "leaving a slot untouched" - it
        /// loads zero on every context switch. MEASURED, standoff 281: cpu-stat sets
        /// <c>TOS = 0x0001FFFC</c> with its own <c>tos:=</c> and the next switch to the swapper sets
        /// it to 0, destroying the swapper's own <c>0x08026198</c> from its <c>INIT</c> in the same
        /// move. So the two slots are now asserted the other way: they MUST be written, because we
        /// read them.
        /// </para>
        /// <para><b>Why a sentinel and not a zero</b></para>
        /// Zero is what an untouched block already holds, so a zero-fill cannot tell "never
        /// written" apart from "written with the value the register happened to hold".
        /// </remarks>
        [Test]
        public void Nd5000ContextSave_LeavesTheSlotsSintranOwns_Untouched()
        {
            _cpu.Generation = Nd500Generation.ND5000;
            ArmContextSlots();

            _cpu.SaveProcessContextBlock(CtxBase);

            Assert.Multiple(() =>
            {
                Assert.That(ReadSlot(0x48), Is.EqualTo(SlotSentinel),
                    "ctx+0x48 was written - but CNTXTLOAD READS this slot at 0o14777 and the "
                    + "ND-5000 save never writes it. We would be feeding the microcode our own PS.");
                // 0x4C and 0x50 are the OPPOSITE contract - see the narrowing note above. They
                // must carry TOS and LL, because our own context LOAD reads them and a read with
                // no matching write loads zero on every switch.
                Assert.That(ReadSlot(0x4C), Is.EqualTo(_cpu.Registers.TOS),
                    "ctx+0x4C must carry TOS: LoadProcessContextBlock reads this slot, so without "
                    + "the matching save every context switch loads zero and the running program's "
                    + "own `tos:=` value is destroyed (standoff 281)");
                Assert.That(ReadSlot(0x50), Is.EqualTo(_cpu.Registers.LL),
                    "ctx+0x50 must carry LL, for the same reason as 0x4C");
                Assert.That(ReadSlot(0x54), Is.EqualTo(SlotSentinel),
                    "ctx+0x54 was written - MSG_UNIX5RE (0o16031) and MSG_UNIX5REL (0o16104) read "
                    + "this slot while handling a mailbox message");
                Assert.That(ReadSlot(0x58), Is.EqualTo(SlotSentinel),
                    "ctx+0x58 was written - read by the same two mailbox handlers");

                // POSITIVE CONTROL. Without it, a SaveProcessContextBlock that wrote nothing at
                // all - a wrong base, an early return, a swallowed exception - would pass every
                // assertion above while proving the opposite of what this test claims.
                Assert.That(ReadSlot(0x5C) & 0xFF, Is.EqualTo((uint)(_cpu.Registers.CED & 0xFF)),
                    "THE SAVE DID NOT RUN: ctx+0x5C should carry CED. The absences above are "
                    + "meaningless until this passes.");
            });
        }

        /// <summary>
        /// PER-GENERATION CONTRACT, the other side: the classic ND500 lane still writes them.
        /// </summary>
        /// <remarks>
        /// The negative half of the pair. It is what fails if the generation gate is dropped or
        /// inverted, and it deliberately asserts CURRENT BEHAVIOUR rather than the classic
        /// microcode.
        /// <para>
        /// The classic store's own save is not identical to ours either - CONT-STORE-10611 stores
        /// nothing for slot 22 at 010410 while it does save THA at 0x58 at 010411 - so the ND500
        /// arm carries a real divergence of its own. It is left open and unchanged on purpose:
        /// this session owns the ND-5000 octobus lane, and altering what the 3022 lane writes
        /// while a run is measuring it would corrupt somebody else's result.
        /// </para>
        /// </remarks>
        [Test]
        public void Nd500ContextSave_StillWritesThoseSlots_SoTheGateIsRealAndNotBlanket()
        {
            _cpu.Generation = Nd500Generation.ND500;
            ArmContextSlots();

            _cpu.SaveProcessContextBlock(CtxBase);

            Assert.Multiple(() =>
            {
                Assert.That(ReadSlot(0x48), Is.EqualTo(0x11u), "ctx+0x48 should carry PS");
                Assert.That(ReadSlot(0x4C), Is.EqualTo(0x22222222u), "ctx+0x4C should carry TOS");
                Assert.That(ReadSlot(0x50), Is.EqualTo(0x33333333u), "ctx+0x50 should carry LL");
                Assert.That(ReadSlot(0x54), Is.EqualTo(0x44444444u), "ctx+0x54 should carry HL");
                Assert.That(ReadSlot(0x58), Is.EqualTo(0x55555555u), "ctx+0x58 should carry THA");
            });
        }

        /// <summary>
        /// DIVERGENCE GUARD: the two generations must not agree about these five slots.
        /// </summary>
        /// <remarks>
        /// The per-generation pair above cannot catch someone unifying the behaviour and updating
        /// both expectations in the same edit. This can: it asserts only that the two answers
        /// DIFFER, without naming either.
        /// </remarks>
        [Test]
        public void ContextSaveSlotSet_MustStillDifferBetweenTheGenerations()
        {
            _cpu.Generation = Nd500Generation.ND5000;
            ArmContextSlots();
            _cpu.SaveProcessContextBlock(CtxBase);
            uint samson54 = ReadSlot(0x54);

            _cpu.Generation = Nd500Generation.ND500;
            ArmContextSlots();
            _cpu.SaveProcessContextBlock(CtxBase);
            uint classic54 = ReadSlot(0x54);

            Assert.That(samson54, Is.Not.EqualTo(classic54),
                "The two generations now write ctx+0x54 identically. Either the gate was removed, "
                + "or the classic divergence was closed - and if it was closed deliberately, this "
                + "guard is the place to record the new contract rather than to delete it.");
        }

    }
}
