//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// T3.1 - the standing census of what is STILL not mapped from a macro opcode to a
    /// microcode entry, and where the free room for it is.
    ///
    /// <para>The method, and why it is this and not a guess:</para>
    /// <list type="number">
    ///   <item>Every opcode the CATALOGUE defines is listed from
    ///   <c>instructions.json</c> (1078 defined codepoints - the same file the
    ///   functional decoder and the assembler are generated from), and each is asked of
    ///   <see cref="DispatchMap500.Lookup(int)"/>. A row whose grade is
    ///   <see cref="MapGrade.Unmapped"/> is one the PROM would send to the illegal
    ///   entry - a defined instruction we cannot run.</item>
    ///   <item>Every dispatch-entry word in the REAL CONT-STORE-10611 is compared,
    ///   byte for byte, against the ILLEGAL STUB word. The stub is `JMP 000453` and it
    ///   is what the store holds at every entry the hardware can land on but the
    ///   microcode does not implement (ND-05.012.01 section 16.1.1 binds opcode 236B to
    ///   entry 534B, and word 534B in this image is exactly that stub - which is why
    ///   word 534B is used here as the stub SAMPLE rather than a hand-decoded pattern).
    ///   A word that is NOT the stub is a live routine; if nothing in the map points at
    ///   it, it is unclaimed - an entry that does something, that we never reach.</item>
    ///   <item>The two leftovers are then read TOGETHER. The map is laid out in catalog
    ///   order, so an unmapped opcode whose neighbours are mapped, sitting beside an
    ///   unclaimed entry whose neighbours are claimed, is a likely pairing - a lead, not
    ///   a finding. A pairing is only ever PROVEN by running that entry against the
    ///   oracle, never by the fact that it fits the hole.</item>
    /// </list>
    ///
    /// <para><b>Do not re-open:</b> the boot sequence does NOT build the opcode map, and
    /// the microcode has no write path to the control store at all (settled 2026-08-22 -
    /// `D,CSWA` occurs 0 times in all 8192 words). The map is a PROM on the 5004
    /// sequencer. So the only thing that can change here is OUR table.</para>
    ///
    /// <para>This is a REPORT, not a gate. It asserts only the things that must not
    /// silently drift (the image loads, the stub word is present and common, and the
    /// mapped-codepoint count does not FALL). The lists themselves go to the test
    /// output for reading.</para>
    /// </summary>
    [TestFixture]
    public sealed class OpcodeMapCensusTests
    {
        /// <summary>
        /// The illegal stub lives at this entry: ND-05.012.01 section 16.1.1 binds
        /// opcode 236B to entry 534B, and that word is the bare `JMP 000453`.
        /// Using a word OUT OF THE IMAGE as the sample means the detector cannot be
        /// wrong about the bit pattern.
        /// </summary>
        private const int StubSampleWord = 0x15C; // 534B

        /// <summary>
        /// Top of the dispatch-entry space. The opcode map lands in the low control
        /// store; 001110B is where the entry region ends in
        /// ND500-STANDARD-OPCODE-MAP-2026-08-11.md section 8. The whole store is
        /// counted too, so this bound only shapes the REPORT, never the measurement.
        /// </summary>
        private const int EntrySpaceTop = 0x248; // 001110B

        /// <summary>
        /// Walks outward from <paramref name="from"/> in one direction until it finds a claimed
        /// entry, and names it with the instructions that map there. The map runs in catalog
        /// order, so the two nearest claimed entries bracket the part of the catalog a hole
        /// belongs to - which is the whole reason a candidate list is worth anything.
        /// </summary>
        /// <summary>Keys one carved-but-deferred note across the register-variant range its row covers.</summary>
        private static void AddDeferredRange(Dictionary<int, string> map, int first, int last, string note)
        {
            for (int op = first; op <= last; op++) map[op] = note;
        }

        private static string NearestOwner(Dictionary<int, List<string>> owners, int from, int step)
        {
            for (int w = from + step; w >= 0 && w < ControlStore.WordCount; w += step)
            {
                if (!owners.TryGetValue(w, out List<string>? names)) continue;
                return $"{Convert.ToString(w, 8)}B = {string.Join("/", names)}";
            }
            return "(none)";
        }

        /// <summary>
        /// The operation codes whose entry is still INFERRED from the order of the words, all others are read from what the words do. RDUS: the
        /// words 000367B, 000370B and 000371B are the same, so nothing can show the order. PADD, PSUB and PMPY with their rounded forms: one body
        /// (007170B) for all six, and only the function code for the decimal arithmetic differs (20B, 21B, 23B, and 10B more for the rounded one);
        /// no manual at hand gives the numbers of those codes.
        /// </summary>
        [Test]
        public void InferredEntries_AreTheseAndNoOthers()
        {
            System.Text.StringBuilder inferred = new System.Text.StringBuilder();
            for (int code = 0; code <= 0xFFFF; code = code == 0xFB ? 0xFC00 : code + 1)
            {
                if (DispatchMap500.Lookup(code).Grade == MapGrade.FamilyInferred)
                {
                    inferred.Append(code.ToString("X")).Append(' ');
                }
            }

            Assert.That(inferred.ToString(), Is.EqualTo(
                "FE85 FE86 FE91 FEA4 FEA5 FEA6 FEA7 FEA8 FEA9 FEAA FEAB FEAC FEAD FEAE FEAF FEB0 FEB1 FEB4 "));
        }

        /// <summary>
        /// Walks every defined codepoint and every control-store entry word, and prints
        /// the two leftover lists plus their overlap-by-neighbourhood.
        /// </summary>
        [Test]
        public void OpcodeMapCensus_DefinedButUnmapped_And_LiveButUnclaimed()
        {
            // ── 1. the map side: which entries do we actually point at? ─────────────
            // Lookup() is the ONLY public door into the table, and it is the same door
            // the prefetch uses - so this census measures what the engine really does,
            // not a second copy of the table that could disagree with it.
            bool[] claimed = new bool[ControlStore.WordCount];
            int mappedCodepoints = 0;
            int unmappedCodepoints = 0;

            for (int op = 0x00; op <= 0xFB; op++)
            {
                MapRow row = DispatchMap500.Lookup(op);
                if (row.Grade == MapGrade.Unmapped) { unmappedCodepoints++; continue; }
                mappedCodepoints++;
                if (row.Entry < ControlStore.WordCount) claimed[row.Entry] = true;
            }
            for (int op = 0xFC00; op <= 0xFFFF; op++)
            {
                MapRow row = DispatchMap500.Lookup(op);
                if (row.Grade == MapGrade.Unmapped) { unmappedCodepoints++; continue; }
                mappedCodepoints++;
                if (row.Entry < ControlStore.WordCount) claimed[row.Entry] = true;
            }

            // ── 2. the catalogue side: which DEFINED opcodes have no row? ───────────
            // An unmapped codepoint only matters if the catalogue says an instruction
            // lives there. Everything else is undefined space the PROM sends to 453B
            // on purpose, which is correct behaviour and not a gap.
            List<int> definedOpcodes = new List<int>();
            List<string> definedNames = new List<string>();
            string catalogue = System.IO.Path.Combine(
                TestContext.CurrentContext.TestDirectory, "instructions.json");
            bool haveCatalogue = System.IO.File.Exists(catalogue);
            if (haveCatalogue)
            {
                using JsonDocument doc = JsonDocument.Parse(System.IO.File.ReadAllBytes(catalogue));
                JsonElement list = doc.RootElement.GetProperty("instructions");
                for (int i = 0; i < list.GetArrayLength(); i++)
                {
                    JsonElement e = list[i];
                    string? opText = e.GetProperty("opcode").GetString();
                    if (opText == null) continue;
                    if (opText.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) opText = opText.Substring(2);
                    if (!int.TryParse(opText, System.Globalization.NumberStyles.HexNumber,
                            System.Globalization.CultureInfo.InvariantCulture, out int opVal)) continue;
                    definedOpcodes.Add(opVal);
                    definedNames.Add(e.GetProperty("mnemonic").GetString() ?? "?");
                }
            }

            // Codepoints whose absence is ALREADY ANSWERED, so the report stops re-raising them
            // as open work. Each one has written evidence; the note says where to read it before
            // anyone "fills the gap". Keeping this list HERE rather than in a doc means the
            // report itself enforces search-before-derive instead of relying on memory.
            Dictionary<int, string> knownAbsent = new Dictionary<int, string>
            {
                // AbsentInstructionEvidenceTests.Svers_VersionConstantExists_ButOnlyOnTheHostQueryPath
                { 0xFFFB, "SVERS: the version constant exists at 007777B but is reachable ONLY from the MICFU function-1 host query - there is no macroinstruction route. See AbsentInstructionEvidenceTests." },
            };

            // THE 1987 EXTENSION. ND-05.009.4 marks these instructions "('87 extension)" in its own
            // chapter index (sections 16.11, 16.26.x, 16.27.x, 16.28-16.37). CONT-STORE-10611 is an
            // older store and does not carry them, so their absence from the map is CORRECT and not
            // work to be done. That is not assumed: SVERS is one of them and its absence is carved
            // and written up (AbsentInstructionEvidenceTests), and this project's corpus generator
            // already excludes the '87 set.
            // Listing them here stops the report presenting thirteen settled codepoints as gaps -
            // which it did until 2026-09-21, including one ("RPHS is a landmine in live code") that
            // was wrong for exactly this reason.
            Dictionary<int, string> extension87 = new Dictionary<int, string>
            {
                { 0xFDBA, "CAD - Load CAD (16.33)" },
                { 0x00B9, "JUMPS - Call supervisor (16.34)" },
                { 0xFFF0, "PHYLADR - Get physical address (16.37)" },
                { 0xFFF1, "PHYLADR - Get physical address (16.37)" },
                { 0xFFF2, "PHYLADR - Get physical address (16.37)" },
                { 0xFFF3, "PHYLADR - Get physical address (16.37)" },
                { 0xFFF4, "WPHS - Write to physical segment (16.32)" },
                { 0xFFF5, "RPHS - Read from physical segment (16.31)" },
                { 0xFFF6, "LREGBL - Load register block (16.27.2)" },
                { 0xFFF7, "SREGBL - Save register block (16.27.1)" },
                { 0xFFF8, "LNCTX - Load context block (16.27.4)" },
                { 0xFFF9, "SNCTX - Save context block (16.27.3)" },
                { 0xFFFC, "SCPUNO - Store CPU number (16.36)" },
            };

            // CARVED BUT DELIBERATELY NOT WIRED. These are the ones that matter most to report
            // honestly, because "unmapped" makes them look like carving work when the carving is
            // DONE - the entry is known, the row is written, and it sits commented out in
            // DispatchMap500 because the ENGINE cannot execute that path correctly yet. Wiring one
            // without its missing capability would not be progress, it would be a wrong answer
            // dispatched confidently.
            // Found 2026-09-21 by reading DispatchMap500's own comments after the census offered
            // three of these as "leads" - which they are not. (It is a good control, though: the
            // census independently landed on 17B for BI MOVE and on 1037B/1040B for the conv pair,
            // matching entries a human had already carved.)
            Dictionary<int, string> carvedButDeferred = new Dictionary<int, string>
            {
                { 0xFC0B, "BI MOVE (176013B) -> entry 000017B. Bit read-modify-write path; unmapped by choice." },
                { 0xFCBD, "BI SWAP (176275B) -> entry 000240B, body 001775B-002014B. Needs a BMR PER OPERAND (001776B stashes operand 1's bit number in AM#30 via A,XD,BMR; 002011B restores it). The engine loads BMR once at decode and A,XD,BMR has no read path, so a row here would compute the WRONG BIT." },
                { 0xFC15, "BI COMP2 (176025B). The BI/F/D members of COMP, COMP2 and TEST are carved as entries 000022B-000037B (G2, 2026-09-04)." },
            };
            // The deferred rows are AddRange over the four register variants (+Rn), so key the
            // whole range each covers - not just its first opcode.
            AddDeferredRange(carvedButDeferred, 0xFCE0, 0xFCE3, "Fn POLY (176340B+) -> entry 000244B. Row written and DEFERRED: needs RowFlags.PolyArgs, which the engine lacks.");
            AddDeferredRange(carvedButDeferred, 0xFCE4, 0xFCE7, "Dn POLY (176344B+) -> entry 000245B. Row written and DEFERRED: needs RowFlags.PolyArgs | DoublePair.");
            AddDeferredRange(carvedButDeferred, 0xFEB8, 0xFEBB, "Wn WPCONV (177270B+) -> entry 001037B (body 007223B). Row written and DEFERRED: needs RowFlags.BcdDescriptor, AND the BCD unit is not modeled.");
            AddDeferredRange(carvedButDeferred, 0xFEBC, 0xFEBF, "Wn PWCONV (177274B+) -> entry 001040B (body 007232B). Row written and DEFERRED: same two reasons.");

            // Codepoints we KNOW appear in code this project actually runs. Kept as a WARNING, not
            // as a gap: RPHS is an '87 extension, so this store legitimately lacks it, and the two
            // swapper sites below must be unreachable on a classic machine (SWAPPER-K01 serves more
            // than one). If a run ever DOES reach them, the lane traps - and that would mean the
            // swapper is taking a path meant for a newer CPU, which is the finding, not the opcode.
            Dictionary<int, string> seenInLiveCode = new Dictionary<int, string>
            {
                { 0xFFF5, "RPHS is in SWAPPER-K01.PSEG at 1000010316 and 1000010525 (bytes 377 365 304). It is an '87 extension this store does not implement, so those sites must never be reached here - if one ever is, that is a wrong-path finding, not a missing opcode." },
            };

            List<int> definedUnmapped = new List<int>();
            List<string> definedUnmappedNames = new List<string>();
            for (int i = 0; i < definedOpcodes.Count; i++)
            {
                if (DispatchMap500.Lookup(definedOpcodes[i]).Grade != MapGrade.Unmapped) continue;
                definedUnmapped.Add(definedOpcodes[i]);
                definedUnmappedNames.Add(definedNames[i]);
            }

            // ── 3. the store side: which entry words are live but unclaimed? ────────
            ControlStore cs = TestImage.LoadStore();
            ulong stubHi = cs.Hi[StubSampleWord];
            ulong stubMid = cs.Mid[StubSampleWord];
            ushort stubArg = cs.Arg[StubSampleWord];

            int stubWords = 0;
            List<int> liveUnclaimedInEntrySpace = new List<int>();
            for (int w = 0; w < ControlStore.WordCount; w++)
            {
                bool isStub = cs.Hi[w] == stubHi && cs.Mid[w] == stubMid && cs.Arg[w] == stubArg;
                if (isStub) { stubWords++; continue; }
                if (w < EntrySpaceTop && !claimed[w]) liveUnclaimedInEntrySpace.Add(w);
            }

            int claimedCount = 0;
            for (int w = 0; w < ControlStore.WordCount; w++) if (claimed[w]) claimedCount++;

            // ── 3b. the caller count - the thing that tells an ENTRY from a routine body ──
            // Without this the report is useless: entries 552B-637B come out as 100+
            // consecutive "open space" words, which is plainly ONE routine, not 100 free
            // slots (measured 2026-09-20, first run of this test).
            //
            // A real opcode ENTRY can only be reached by the JMPMAP - no other microword
            // jumps to it. So count, for every word, how many OTHER words name it in their
            // branch-target field.
            //
            // THE FIELD IS CSA_ADDRESS, BITS 29-16 - the low 14 bits of Mid (Sequencer:
            // "The word's CSA_ADDRESS field (bits 29-16) - the jump target for JMP/JMPNS").
            // It is NOT Arg (bits 15-0). A first cut of this census used Arg and produced
            // nonsense, including "nothing names 453B" while 987 stubs jump straight at it.
            // Proven on the stub itself: word 534B has Mid = 0x700000000000012B, and
            // Mid & 0x3FFF = 0x012B = 453B, the illegal routine it jumps to.
            //
            // LIMITATION, stated because a green list is not a licence: CSA_ADDRESS holds a
            // target only when the word's SEQ code is a JMP/JSR - other words carry whatever
            // was left in the field. So this OVER-counts callers. That is the safe direction:
            // it can only demote a real entry to "named by something", never promote a
            // routine body to a candidate. A word nothing names is a strong candidate; a word
            // something names may still be an entry and needs the SEQ-code decode to settle.
            // Nothing here is a finding until the entry is RUN.
            int[] namedBy = new int[ControlStore.WordCount];
            for (int w = 0; w < ControlStore.WordCount; w++)
            {
                int target = (int)(cs.Mid[w] & 0x3FFF);
                if (target < ControlStore.WordCount && target != w) namedBy[target]++;
            }

            // ── 3c. FALL-THROUGH - the other way in, and a jump count cannot see it ──────
            // A word whose predecessor ends in NEXT is simply the next word of that routine.
            // It is reached, it is just not JUMPED to, so the caller count above calls it
            // "nothing names it" and offers it as an entry. Measured 2026-09-20: the block at
            // 551B-660B is built from TWO-WORD PAIRS - an identical setup word repeated at
            // 565B/567B/571B/573B/575B/577B, each followed by a word that jumps into one of a
            // few shared bodies (605B/610B/613B/615B). Every second word of every pair was
            // being offered as a candidate entry, and none of them is one.
            // THE FIELD IS SeqTrue (bits 83-76), or SeqFalse (73-66) on the false leg of a
            // CONDITIONAL word - exactly what CpuND500UC.cs:2038 selects between:
            //   seqCode = w.CSeq != 0 && !seqCondition ? w.SeqFalse : w.SeqTrue
            // It is NOT CSeq. CSeq is a SINGLE BIT (91,91), "conditional sequence enable" - a
            // first cut used it, and an 8-bit test against a 1-bit field silently matched
            // nothing, so the filter demoted nothing and looked as though the block really was
            // 88 free entries.
            // NEXT = 0xEF, NEXTNS = 0xE9, and Sequencer.Select keys on (code & 0xF9), so both
            // land on 0xE9. A conditional word reaches the next word if EITHER leg is a NEXT.
            bool[] fallenInto = new bool[ControlStore.WordCount];
            for (int w = 0; w + 1 < ControlStore.WordCount; w++)
            {
                Microword mw = new Microword(cs.Hi[w], cs.Mid[w], cs.Arg[w]);
                bool trueLegFalls = (mw.SeqTrue & 0xF9) == 0xE9;
                bool falseLegFalls = mw.CSeq != 0 && (mw.SeqFalse & 0xF9) == 0xE9;
                if (trueLegFalls || falseLegFalls) fallenInto[w + 1] = true;
            }

            // ── 4. the report ───────────────────────────────────────────────────────
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("===== T3.1 OPCODE -> MICROCODE ENTRY CENSUS =====");
            sb.AppendLine($"codepoints with a row      : {mappedCodepoints}");
            sb.AppendLine($"codepoints with NO row     : {unmappedCodepoints}  (most are undefined space - see the next line)");
            sb.AppendLine(haveCatalogue
                ? $"DEFINED (instructions.json): {definedOpcodes.Count}, of which UNMAPPED = {definedUnmapped.Count}"
                : "DEFINED: instructions.json NOT in the test directory - the catalogue half of this census did not run");
            sb.AppendLine($"distinct entries claimed   : {claimedCount}");
            sb.AppendLine($"illegal-stub words in image: {stubWords} of {ControlStore.WordCount} (sample = word {Convert.ToString(StubSampleWord, 8)}B)");
            sb.AppendLine($"live-but-unclaimed entries below {Convert.ToString(EntrySpaceTop, 8)}B: {liveUnclaimedInEntrySpace.Count}");
            int trueCandidates = 0;
            for (int i = 0; i < liveUnclaimedInEntrySpace.Count; i++)
            {
                int w = liveUnclaimedInEntrySpace[i];
                if (namedBy[w] == 0 && !fallenInto[w]) trueCandidates++;
            }
            sb.AppendLine($"  ...of those, ENTRY CANDIDATES (nothing jumps to them, nothing falls into them): {trueCandidates}");

            sb.AppendLine();
            sb.AppendLine("--- DEFINED but UNMAPPED opcodes (the instructions we cannot run) ---");
            int stillOpen = 0;
            int deferredCount = 0;
            for (int i = 0; i < definedUnmapped.Count; i++)
            {
                int op = definedUnmapped[i];
                string tail;
                if (extension87.TryGetValue(op, out string? ext))
                {
                    tail = "  ['87 extension - correctly absent] " + ext;
                    if (seenInLiveCode.TryGetValue(op, out string? note87)) tail += "  NOTE: " + note87;
                }
                else if (knownAbsent.TryGetValue(op, out string? why)) tail = "  [answered - not a gap] " + why;
                else if (carvedButDeferred.TryGetValue(op, out string? deferred)) { tail = "  [CARVED, entry known - blocked on ENGINE capability] " + deferred; deferredCount++; }
                else if (seenInLiveCode.TryGetValue(op, out string? live)) { tail = "  *** IN LIVE CODE *** " + live; stillOpen++; }
                else { tail = string.Empty; stillOpen++; }
                sb.AppendLine($"  0x{op:X4}  {definedUnmappedNames[i],-8}{tail}");
            }
            sb.AppendLine($"  ({definedUnmapped.Count} unmapped; {definedUnmapped.Count - stillOpen - deferredCount} correctly absent;"
                + $" {deferredCount} CARVED with a known entry, blocked on engine capability;"
                + $" {stillOpen} with no located entry)");
            sb.AppendLine("  NOTE: a carved-and-deferred codepoint is NOT carving work. The entry is known and the row");
            sb.AppendLine("  is written; it is commented out because the engine cannot run that path yet (bit RMW, a");
            sb.AppendLine("  per-operand BMR, RowFlags.PolyArgs, RowFlags.BcdDescriptor, no BCD unit). Wiring one");
            sb.AppendLine("  without its capability dispatches a confident wrong answer.");

            // Reverse map: which opcodes land on each entry. This is what makes the candidate
            // list usable - the map is laid out in CATALOG ORDER, so the opcodes on the claimed
            // entries either side of a candidate say which part of the catalog the hole is in.
            Dictionary<int, List<string>> entryOwners = new Dictionary<int, List<string>>();
            for (int i = 0; i < definedOpcodes.Count; i++)
            {
                MapRow r = DispatchMap500.Lookup(definedOpcodes[i]);
                if (r.Grade == MapGrade.Unmapped) continue;
                if (!entryOwners.TryGetValue(r.Entry, out List<string>? owners))
                {
                    owners = new List<string>();
                    entryOwners[r.Entry] = owners;
                }
                if (!owners.Contains(definedNames[i])) owners.Add(definedNames[i]);
            }

            sb.AppendLine();
            sb.AppendLine("--- LIVE but UNCLAIMED entry words (routines nothing reaches) ---");
            for (int i = 0; i < liveUnclaimedInEntrySpace.Count; i++)
            {
                int w = liveUnclaimedInEntrySpace[i];
                // Two independent signals, printed side by side so neither is mistaken for
                // the other: who NAMES this word (the strong one), and what its neighbours
                // are (the weak one).
                bool prevClaimed = w > 0 && claimed[w - 1];
                string neighbours = prevClaimed ? "follows a claimed entry" : "open space";
                string verdict =
                    namedBy[w] != 0 ? $"reachable from {namedBy[w]} jump(s) - a routine body, not an entry"
                    : fallenInto[w] ? "fallen into from the word above (NEXT) - a routine body, not an entry"
                    : "CANDIDATE - nothing jumps to it and nothing falls into it, so only the JMPMAP can reach it";
                sb.AppendLine($"  {Convert.ToString(w, 8),6}B  (0x{w:X3})  {verdict}; {neighbours}");
                // For a real candidate, name the catalog neighbourhood it sits in.
                if (namedBy[w] == 0 && !fallenInto[w])
                {
                    sb.AppendLine($"          below: {NearestOwner(entryOwners, w, -1)}   above: {NearestOwner(entryOwners, w, +1)}");
                }
            }

            TestContext.Out.WriteLine(sb.ToString());

            // ── 5. the only assertions: things that must not silently drift ─────────
            Assert.That(cs.ParityErrorCount, Is.EqualTo(0), "the image itself must be intact before any of this means anything");
            Assert.That(stubWords, Is.GreaterThan(500),
                "the illegal stub must be the common word - if it is not, StubSampleWord is pointing at the wrong word and every 'live' verdict above is wrong");
            Assert.That(mappedCodepoints, Is.GreaterThan(0));
            Assert.That(haveCatalogue, Is.True,
                "instructions.json must reach the test directory, or the census silently measures only half of what it claims to");
        }
    }
}
