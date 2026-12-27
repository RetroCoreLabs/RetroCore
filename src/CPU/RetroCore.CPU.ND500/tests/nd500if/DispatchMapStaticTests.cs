//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: DispatchMapStaticTests.cs
// PURPOSE: Validate DispatchMap500's rows against the REAL control store,
//          statically. No boot, no oracle, no hardware - seconds per run.
//
// WHY THIS EXISTS. The opcode->entry map PROM (5004 SEQUENCER) was never
// dumped, so every row in DispatchMap500 is a reconstruction. Until now a row
// could only be confirmed by running a boot or hand-building an oracle case -
// minutes per bit of information, which is why only 60 of 691 rows reached
// OracleVerified while 69 sat at FamilyInferred indefinitely.
//
// But a row does NOT have to be taken on faith. A MapRow declares an
// OperandShape, a Typ and a StoreShape. The entry microword INDEPENDENTLY
// encodes the same three facts in its OR-logic bits (ORA/ORB/ORD), its TYP
// field and its MEMWR bit. Two independent statements of one truth - so a
// disagreement is a PROVABLE defect, offline, with no hardware involved.
//
// WHAT THIS DOES *NOT* CATCH - CORRECTED 2026-08-22, MEASURED.
// This file previously claimed it would have caught the `ote1=:` defect (a row
// whose microcode writes through `AA,EA2`, i.e. operand TWO's address, while
// the row declares one operand - it wrote through a stale EA2 and silently
// corrupted memory, costing a 23-minute hang and a false "boot-confirmed"
// claim). IT WOULD NOT HAVE. The claim was made without checking, and the
// check disproves it:
//   000500  ALU,ADIR A,XD,SARG SARG=000164 D,AM#25 JMP ADDR=012461 SLOW2
//   012471  ALU,ADIR A,AM#27 ORD MEM,WR4 JMP ADDR=000266 W,MEM ST,SAVA
//           PASSAA AA,EA2 AB,IX
// 000500B is the ENTRY (the JMPMAP target) and carries no ORMEM and no MEMWR
// at all. The offending write is in the BODY word 012471B, which these tests
// never look at - every check here inspects the entry word ONLY.
//
// So the honest scope: this catches rows whose ENTRY word contradicts the row.
// It does not catch rows whose entry looks innocent and whose body does the
// damage - and `ote1=:` is precisely that shape. Extending the checks to
// follow the entry's JMP chain a few words into the body is the obvious next
// step and is the only thing that would close this class.
//
// WHY THE ASSERTIONS ARE ONE-DIRECTIONAL. The entry word is the FIRST word of
// a routine, not the whole routine. A row can legitimately declare more than
// the entry word shows, because a later word does the delivery (e.g. the
// second ORB of a DoublePair operand, or a store whose MEMWR lives in the
// body). So each check below is written as an IMPLICATION that only fires when
// the entry word makes a POSITIVE statement, never as an equality. A test that
// demanded equality would be red for ~200 legitimate rows and would be deleted
// within a day - worse than no test.
// ============================================================================

using System.Collections.Generic;
using RetroCore.CPU.Microcode.ND500UC;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.nd500if
{
    [TestFixture]
    [Category("ND500")]
    [Category("ND500IF")]
    public class DispatchMapStaticTests
    {
        private ControlStore _cs = null!;

        /// <summary>Every real macro codepoint: 0x00-0xFB single byte (0xFC-0xFF
        /// are two-byte PREFIXES, not opcodes) plus 0xFC00-0xFFFF.</summary>
        private static IEnumerable<int> AllCodepoints()
        {
            for (int op = 0x00; op <= 0xFB; op++)
            {
                yield return op;
            }
            for (int op = 0xFC00; op <= 0xFFFF; op++)
            {
                yield return op;
            }
        }

        [SetUp]
        public void Setup()
        {
            _cs = new ControlStore();
            _cs.LoadImage(System.IO.Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "CONT-STORE-10611.DATA"));
        }

        /// <summary>
        /// Bytes delivered for a microword TYP code (W=0 F=1 HW=2 BY=3).
        /// W and F are BOTH 32-bit on this machine - that is why the width, not
        /// the TYP code, is the thing worth comparing.
        /// </summary>
        private static int TypWidth(byte typ)
        {
            switch (typ)
            {
                case 0: return 4;   // W
                case 1: return 4;   // F  - same width as W
                case 2: return 2;   // HW
                default: return 1;  // BY
            }
        }

        private Microword WordAt(int csAddress)
        {
            return new Microword(_cs.Hi[csAddress], _cs.Mid[csAddress], _cs.Arg[csAddress]);
        }

        /// <summary>
        /// True when the control-store word is the illegal-instruction stub
        /// `JMP 000453` - i.e. an entry that cannot execute. Identified by
        /// COMPARING AGAINST THE REAL STUB WORD rather than by hand-decoding a
        /// jump: whatever bit pattern 10611 uses for `ALU,A-1 JMP ADDR=000453`,
        /// the 987 stub words in the image all carry it, and so does the word
        /// the illegal entry itself is reached from.
        /// </summary>
        private bool IsIllegalStub(int csAddress)
        {
            // 000625B / 000626B are two of the known stub words (verified
            // 2026-08-22 in the listing: `ALU,A-1 A,A#0/A,AM#0 JMP ADDR=000453`).
            // Use 000625B as the reference pattern.
            const int referenceStub = 0x195;    // 625 octal
            return _cs.Hi[csAddress] == _cs.Hi[referenceStub]
                && _cs.Mid[csAddress] == _cs.Mid[referenceStub]
                && _cs.Arg[csAddress] == _cs.Arg[referenceStub];
        }

        [Test]
        public void TheReferenceStubWord_ReallyIsTheIllegalStub()
        {
            // Guard the guard. If 000625B ever stopped being the `JMP 000453`
            // stub, IsIllegalStub would silently match nothing and both tests
            // below would pass vacuously - the worst failure mode a validation
            // test can have.
            Microword stub = WordAt(0x195);
            Assert.That(stub.CsaAddress, Is.EqualTo(DispatchMap500.IllegalEntry),
                "000625B must be a jump to the illegal entry 000453B");

            // And it must be common - the illegal stub fills the unused map
            // slots and the free WCS area. A handful would mean we picked a
            // one-off word that merely happens to jump there.
            int stubCount = 0;
            for (int a = 0; a < ControlStore.WordCount; a++)
            {
                if (IsIllegalStub(a))
                {
                    stubCount++;
                }
            }
            Assert.That(stubCount, Is.GreaterThan(500),
                $"expected the illegal stub to fill hundreds of words, found {stubCount}");
            TestContext.WriteLine($"illegal-stub words in the image: {stubCount}");
        }

        [Test]
        public void NoMappedRow_PointsAtAnIllegalStub_ExceptReservedUserCodepoints()
        {
            // A populated row whose entry is the `JMP 000453` stub cannot
            // execute - dispatching there sets the illegal-instruction bit and
            // stops. That is CORRECT for the guide ch.16 reserved
            // user-instruction codepoints (the map slot is real hardware; this
            // control store simply has no implementation behind it), which is
            // exactly what MapGrade.ManualDocumented marks. For every OTHER
            // grade it is a reconstruction defect: we claimed an instruction is
            // implemented at an address that traps.
            List<string> offenders = new List<string>();
            int manualStubs = 0;
            int manualLive = 0;

            foreach (int op in AllCodepoints())
            {
                MapRow row = DispatchMap500.Lookup(op);
                if (row.Grade == MapGrade.Unmapped)
                {
                    continue;
                }
                bool stub = IsIllegalStub(row.Entry);
                if (row.Grade == MapGrade.ManualDocumented)
                {
                    // Counted, not failed - see the comment above.
                    if (stub)
                    {
                        manualStubs++;
                    }
                    else
                    {
                        manualLive++;
                    }
                    continue;
                }
                if (stub)
                {
                    offenders.Add(
                        $"opcode 0x{op:X2} grade {row.Grade} -> entry "
                        + $"{System.Convert.ToString(row.Entry, 8)}B is the illegal stub");
                }
            }

            TestContext.WriteLine(
                $"ManualDocumented rows: {manualStubs} stubs (reserved, expected), "
                + $"{manualLive} with real microcode behind them");

            Assert.That(offenders, Is.Empty,
                "these rows claim an implemented instruction but dispatch to the "
                + "illegal stub:\n  " + string.Join("\n  ", offenders));
        }

        [Test]
        public void DeclaredShape_MatchesEntryWordOrLogic()
        {
            // THE SHAPE-AGREEMENT CHECK. Each assertion below is an implication
            // that fires only on a POSITIVE statement by the entry word - see
            // the file header for why equality would be wrong.
            List<string> mismatches = new List<string>();
            int checkedRows = 0;

            foreach (int op in AllCodepoints())
            {
                MapRow row = DispatchMap500.Lookup(op);
                if (row.Grade == MapGrade.Unmapped || row.Grade == MapGrade.ManualDocumented)
                {
                    continue;   // no row, or a reserved slot with a stub behind it
                }
                if (IsIllegalStub(row.Entry))
                {
                    continue;   // already reported by the stub test
                }

                Microword w = WordAt(row.Entry);
                checkedRows++;
                string who = $"opcode 0x{op:X2} grade {row.Grade} entry "
                    + $"{System.Convert.ToString(row.Entry, 8)}B";

                // (1) NOTHING-TO-DELIVER ROWS. The OR-logic has exactly two
                // sources for an operand path: bytes the decode parsed, or the
                // REGISTER FIELD in the opcode's low bits. A row that declares
                // neither - no operand bytes AND no register field - leaves
                // ORA/ORB with nothing to deliver, so an entry word that asks
                // for one is a defect.
                //
                // NARROWED 2026-08-22. The first version of this check omitted
                // the register-field condition and fired on ~30 SemanticVerified
                // rows (entries 40B/42B/43B, the register-to-register family):
                // those carry ORA=1 with OperandShape.None because ORA is
                // delivering Rn from the opcode, exactly as designed. ORA does
                // NOT imply parsed operand bytes. ORD was already excluded for
                // the same reason - it selects a register destination.
                if (row.Shape == OperandShape.None
                    && !row.HasRegisterField
                    && (row.Flags & RowFlags.InlineAddressFirst) == 0
                    && (w.OrA != 0 || w.OrB != 0))
                {
                    mismatches.Add($"{who}: row declares OperandShape.None with no "
                        + $"register field, but the entry word carries ORA={w.OrA} "
                        + $"ORB={w.OrB} - the OR-logic has no source to deliver from");
                }

                // (2) OPERAND WIDTH AGREEMENT. ORT means "the OR-logic supplies
                // the data type"; when the entry word states a TYP itself AND
                // takes an ORB delivery, that TYP governs the read. A row whose
                // declared type implies a DIFFERENT NUMBER OF BYTES is a real
                // defect - the operand gets read at the wrong width and the
                // post-index scale is wrong too.
                //
                // The comparison is on WIDTH, not on the TYP code, and that
                // distinction is load-bearing. W and F are both 32-bit with the
                // same scale, so they are interchangeable for a delivery and the
                // microcode does not bother to state TYP,F where it makes no
                // difference: measured 2026-08-22, the conversion grid's
                // source-F subblock carries TYP,F on 000420B and 000424B but
                // NOTHING (= TYP,W) on the F->integer cells 000421B/000422B/
                // 000423B, all three of which read a float operand. Comparing
                // TYP codes flags those as defects; comparing widths does not,
                // and still catches every BY/H/W confusion - which is the class
                // that actually corrupts a read.
                //
                // Skipped for the double shapes, whose halves are deliberately
                // read at a different width from the row type.
                if (w.OrT == 0 && w.OrB != 0 && row.Shape == OperandShape.GeneralOperand
                    && (row.Flags & (RowFlags.DoublePair | RowFlags.DoubleXbl
                                     | RowFlags.IoWordOperands)) == 0
                    && TypWidth(w.Typ) != TypWidth(row.Typ))
                {
                    mismatches.Add($"{who}: row Typ={row.Typ} ({TypWidth(row.Typ)} bytes) but "
                        + $"the entry word's own TYP={w.Typ} ({TypWidth(w.Typ)} bytes) on an "
                        + "ORB delivery - operand read at the wrong width");
                }

                // (3) STORE SHAPE. A store's entry word reaches memory through
                // the OR-logic memory request (ORMEM) with MEMWR set. The
                // converse is the useful direction: if the ENTRY word already
                // performs an OR-logic memory WRITE, the row must be declaring
                // a shape that writes - StoreShape or OperandDest. A row that
                // declares neither is claiming a pure source operand while its
                // own entry word writes through it. THIS IS THE ote1=: CLASS.
                if (w.OrMem != 0 && w.MemWr != 0 && w.MemRq != 0
                    && !row.StoreShape && !row.OperandDest)
                {
                    mismatches.Add($"{who}: the entry word performs an OR-logic memory "
                        + "WRITE (ORMEM+MEMWR) but the row declares neither StoreShape "
                        + "nor OperandDest - the write has no declared destination");
                }
            }

            TestContext.WriteLine($"rows shape-checked against their entry word: {checkedRows}");
            Assert.That(mismatches, Is.Empty,
                $"{mismatches.Count} row(s) disagree with their own entry microword:\n  "
                + string.Join("\n  ", mismatches));
        }

        [Test]
        public void FamilyInferredRows_AreReportedForReview()
        {
            // Not a pass/fail gate - an inventory. FamilyInferred means the
            // family is certain from microcode signatures but the per-entry
            // assignment inside the block follows manual/type order and is
            // INFERRED. These are the rows most likely to be wrong, so the
            // count and the list are printed for whoever works the map next.
            List<string> rows = new List<string>();
            foreach (int op in AllCodepoints())
            {
                MapRow row = DispatchMap500.Lookup(op);
                if (row.Grade == MapGrade.FamilyInferred)
                {
                    rows.Add($"0x{op:X2} -> {System.Convert.ToString(row.Entry, 8)}B");
                }
            }
            TestContext.WriteLine($"FamilyInferred rows ({rows.Count}):");
            TestContext.WriteLine("  " + string.Join("\n  ", rows));
            Assert.That(rows, Is.Not.Empty, "the map should still carry inferred rows");
        }
    }
}
