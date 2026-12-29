//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500.Servicer
{
    public sealed partial class Nd500MicrocodeServicer
    {
        /// <summary>The page-fault records posted to SINTRAN: how many of each kind, and the last ones in order.</summary>
        private sealed class PageFaultLog
        {
            /// <summary>
            /// DIAGNOSTIC: full census of the page-fault records we posted, keyed by the fields that
            /// decide how the fault is classified.
            /// </summary>
            /// <remarks>
            /// <para><b>Why a census and not a counter</b></para>
            /// The question this answers - "is subtype 7 behaving differently from the subtypes that
            /// ARE serviced" - cannot be answered by any single number. It needs the whole
            /// distribution, on a failing run and on a passing one, because the last time a subtype was
            /// blamed here the actual discriminator turned out to be the fault COUNT per instruction
            /// and the subtype was innocent. A census shows both at once; a counter shows neither.
            /// <para>
            /// Key is <c>subtype|sideBit</c>, MMWHERE nibble and psn. Per key it holds the number of
            /// faults, the number of DISTINCT fault addresses, and the worst repeat count for a single
            /// address - that last one is what separates "many pages faulting once" (normal demand
            /// paging) from "one page faulting forever" (the symptom).
            /// </para>
            /// </remarks>
            private readonly System.Collections.Generic.Dictionary<string, PageFaultCensusEntry>
                _pageFaultCensus = new System.Collections.Generic.Dictionary<string, PageFaultCensusEntry>();

            /// <summary>Counts one posted page-fault record and keeps it at the end of the ring.</summary>
            /// <param name="censusKey">What the census counts it under.</param>
            /// <param name="trapAddress">The faulting address SINTRAN was told about.</param>
            /// <param name="psn">Physical segment number in the record.</param>
            /// <param name="subtypeWithSide">The kind of fault with the side bit, as posted.</param>
            /// <param name="isInstruction">True for a fault on the instruction side.</param>
            /// <param name="where">The MMWHERE nibble.</param>
            /// <param name="trappingPc">The faulting instruction's P, as posted.</param>
            /// <param name="writeBit">True for a write fault.</param>
            public void Note(string censusKey, uint trapAddress, uint psn, ushort subtypeWithSide,
                bool isInstruction, uint where, uint trappingPc, bool writeBit)
            {
                _pageFaultRecordsPosted++;
                PageFaultCensusEntry bucket;
                if (!_pageFaultCensus.TryGetValue(censusKey, out bucket))
                {
                    bucket = new PageFaultCensusEntry();
                    _pageFaultCensus[censusKey] = bucket;
                }
                bucket.Count++;
                int seen;
                bucket.Addresses.TryGetValue(trapAddress, out seen);
                bucket.Addresses[trapAddress] = seen + 1;

                // ORDERED copy of the same record - see _pageFaultRing. Written here, beside
                // the census and for the same reason: this is post-mapping, the value SINTRAN
                // actually receives.
                int slot = _pageFaultRingNext % _pageFaultRing.Length;
                _pageFaultRing[slot].Seq = _pageFaultRecordsPosted;
                _pageFaultRing[slot].EventSeq = Nd500EventClock.Peek();
                _pageFaultRing[slot].TrapAddress = trapAddress;
                _pageFaultRing[slot].Psn = psn;
                _pageFaultRing[slot].SubtypeWithSide = subtypeWithSide;
                _pageFaultRing[slot].IsInstruction = isInstruction;
                _pageFaultRing[slot].Where = where;
                _pageFaultRing[slot].TrappingPc = trappingPc;
                _pageFaultRing[slot].WriteBit = writeBit;
                _pageFaultRingNext++;
            }

            /// <summary>Total 46B page-fault records posted - the census denominator.</summary>
            private int _pageFaultRecordsPosted;

            /// <summary>
            /// Total 46B page-fault records posted, on either generation.
            /// </summary>
            /// <remarks>
            /// Public so a harness can CHECK it against <see cref="TrapStopsPosted"/> instead of
            /// reading the rendered census text. Until 2026-09-04 only the ND-500 arm incremented it,
            /// so on the octobus lane it was zero by construction and the census printed a confident
            /// "none" that was quoted as evidence for weeks. Both arms increment it now, which is what
            /// makes an automated cross-check meaningful rather than decorative.
            /// </remarks>
            public int PageFaultRecordsPosted
            {
                get { return _pageFaultRecordsPosted; }
            }

            /// <summary>
            /// ORDERED tail of posted page-fault records - what the census cannot answer.
            /// </summary>
            /// <remarks>
            /// <para>
            /// The census above aggregates by subtype/psn, so it says WHAT KINDS of fault occurred and
            /// can never say WHICH ONE CAME LAST. Measured 2026-08-28: a run posted 74 fault records
            /// and SINTRAN printed exactly one "Illegal physical segment", and nothing in the capture
            /// linked the two. 71 of the 74 were ordinary segment-22 code faults; the outlier was a
            /// single psn=5 at 0xBDD21319 - segment 23, offset ~93 MB into a segment with 1.1 MB
            /// mapped. Which of them the swapper actually refused was not answerable.
            /// </para>
            /// <para>
            /// A RING, not a first-N cap. The interesting event is LATE - a cap fills during the
            /// swapper boot and then records nothing of the failure it was added for.
            /// </para>
            /// <para>
            /// Every field is kept per record, not just the newest value. A "last one wins" field has
            /// both caused a bug in this project and blinded the diagnostic built to find it.
            /// </para>
            /// </remarks>
            private readonly PageFaultRecord[] _pageFaultRing = new PageFaultRecord[128];

            /// <summary>Next write slot in <see cref="_pageFaultRing"/>; also the count until it wraps.</summary>
            private int _pageFaultRingNext;

            /// <summary>One posted page-fault record, in order. Sequence is explicit, never inferred.</summary>
            private struct PageFaultRecord
            {
                /// <summary>1-based posting order - matches the census denominator.</summary>
                public int Seq;

                /// <summary>
                /// Position on the SHARED <see cref="Nd500EventClock"/>, so this fault can be
                /// ordered against the MON trail, the trap records and the watch hits.
                /// </summary>
                /// <remarks>
                /// <see cref="Seq"/> above is a LOCAL index (which fault this is); it cannot be
                /// compared with anything outside this ring. MEASURED 2026-08-29: with only local
                /// counters, "did the loader error first, or did our bad resume earn the error"
                /// could not be answered from a capture that contained both events - the console is
                /// live while every ring is dumped at test end, so LINE ORDER means nothing.
                /// </remarks>
                public long EventSeq;

                /// <summary>The faulting address SINTRAN was told about.</summary>
                public uint TrapAddress;

                /// <summary>Physical segment number carried in the record.</summary>
                public uint Psn;

                /// <summary>ND-500 subtype OR'd with the side bit, as posted.</summary>
                public ushort SubtypeWithSide;

                /// <summary>True when the fault was on the instruction side.</summary>
                public bool IsInstruction;

                /// <summary>MMWHERE nibble, kept so an unmapped value stays visible as itself.</summary>
                public uint Where;

                /// <summary>
                /// The faulting instruction's P as posted (HW 0o12-0o13). The swapper's 22B handler
                /// probes the instruction bytes at THIS address (swapper-k01-pseg 1000020324) to decide
                /// "is this a write" when the status halfword's write bit is clear, so a wrong P here
                /// changes the answer to a fault whose address is right. Added 2026-09-23 for B4.
                /// </summary>
                public uint TrappingPc;

                /// <summary>True when bit 9 (0x0200) of the posted status halfword was set = a WRITE fault.</summary>
                public bool WriteBit;
            }

            /// <summary>One census bucket: how many, how spread out, and how badly repeated.</summary>
            private sealed class PageFaultCensusEntry
            {
                /// <summary>Number of faults posted in this bucket.</summary>
                public int Count;

                /// <summary>Fault address -> how many times that exact address faulted.</summary>
                public readonly System.Collections.Generic.Dictionary<uint, int> Addresses
                    = new System.Collections.Generic.Dictionary<uint, int>();
            }

            /// <summary>
            /// Renders the ORDERED tail of posted page-fault records, newest last.
            /// </summary>
            /// <remarks>
            /// Read this against the console transcript: the LAST line here is the fault SINTRAN was
            /// told about most recently before whatever the console shows. That is the link the census
            /// cannot provide, because it aggregates.
            /// <para>
            /// The header states whether the ring WRAPPED. A ring that has dropped older records looks
            /// exactly like a short run otherwise, and "the fault is not in this list" would then be a
            /// statement about the ring rather than about the machine.
            /// </para>
            /// </remarks>
            /// <returns>A multi-line report, or a line saying nothing was posted.</returns>
            public string PageFaultRingReport()
            {
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                if (_pageFaultRingNext == 0)
                    return "page-fault ring: EMPTY - no 46B records were posted.";

                bool wrapped = _pageFaultRingNext > _pageFaultRing.Length;
                int shown = wrapped ? _pageFaultRing.Length : _pageFaultRingNext;
                sb.Append("page-fault ring: ").Append(shown).Append(" of ").Append(_pageFaultRingNext)
                  .Append(" posted, oldest first");
                if (wrapped)
                    sb.Append(" - WRAPPED, so the first ").Append(_pageFaultRingNext - _pageFaultRing.Length)
                      .Append(" record(s) are GONE and absence from this list proves nothing about them");
                sb.Append(System.Environment.NewLine);

                int start = wrapped ? _pageFaultRingNext % _pageFaultRing.Length : 0;
                for (int i = 0; i < shown; i++)
                {
                    int slot = (start + i) % _pageFaultRing.Length;
                    PageFaultRecord r = _pageFaultRing[slot];
                    uint segment = (r.TrapAddress >> 27) & 0x1F;
                    sb.Append("  #").Append(r.Seq).Append(" @[").Append(r.EventSeq).Append(']')
                      .Append(" addr=0x").Append(r.TrapAddress.ToString("X8"))
                      .Append(" seg=").Append(segment)
                      .Append(" offset=0x").Append((r.TrapAddress & 0x07FFFFFFu).ToString("X7"))
                      .Append(" psn=").Append(r.Psn)
                      .Append(" subtype=").Append(System.Convert.ToString(r.SubtypeWithSide, 8)).Append('B')
                      .Append(" side=").Append(r.IsInstruction ? "inst" : "data")
                      .Append(" where=0x").Append(r.Where.ToString("X"))
                      .Append(" pc=0x").Append(r.TrappingPc.ToString("X8"))
                      .Append(r.WriteBit ? " WRITE" : " read")
                      .Append(System.Environment.NewLine);
                }
                return sb.ToString();
            }

            /// <summary>
            /// Renders the page-fault census, with the reconciliation that makes it checkable.
            /// </summary>
            /// <param name="generation">The machine type, named in the report.</param>
            /// <returns>
            /// A multi-line report, or a line saying no page-fault records were posted.
            /// </returns>
            public string PageFaultCensusReport(Nd500Generation generation)
            {
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                sb.Append("page-fault records posted: ").Append(_pageFaultRecordsPosted);

                if (_pageFaultRecordsPosted == 0)
                {
                    // NAME THE GENERATION. Until 2026-09-04 only the ND-500 arm censused, so on the
                    // ND-5000 lane this printed a confident 0 that could not have been anything else -
                    // and it was read as "no page faults happened" for weeks (BUGS.md B16). Both arms
                    // census now, so a 0 here is a real 0; saying which generation produced it is what
                    // lets the next reader check that claim instead of trusting it.
                    sb.Append(" - none posted, on generation ").Append(generation)
                      .Append(". Both the ND-500 (46B subtype-mapped) and ND-5000 (raw MMS) arms ")
                      .Append("census since 2026-09-04, so this is a real zero and not a blind one: ")
                      .Append("either the run never page-faulted, or the trap never reached the ")
                      .Append("trap-stop poster at all. The trap-stop log says which.");
                    return sb.ToString();
                }

                // THE DENOMINATOR CHECK. A census that silently dropped a fault would still print a
                // confident-looking table, so make the buckets reconcile against the independent
                // total. This is the fix for taxonomy failure 7 - a single number can only be
                // believed, never checked.
                int bucketed = 0;
                foreach (System.Collections.Generic.KeyValuePair<string, PageFaultCensusEntry> kv in _pageFaultCensus)
                    bucketed += kv.Value.Count;
                sb.Append(bucketed == _pageFaultRecordsPosted
                    ? "  [buckets reconcile]"
                    : "  [MISMATCH - buckets sum to " + bucketed + ", census is INCOMPLETE and must not be read as one]");
                sb.AppendLine();

                foreach (System.Collections.Generic.KeyValuePair<string, PageFaultCensusEntry> kv in _pageFaultCensus)
                {
                    int worstRepeat = 0;
                    uint worstAddress = 0;
                    foreach (System.Collections.Generic.KeyValuePair<uint, int> a in kv.Value.Addresses)
                    {
                        if (a.Value <= worstRepeat) continue;
                        worstRepeat = a.Value;
                        worstAddress = a.Key;
                    }
                    sb.Append("  ").Append(kv.Key)
                      .Append(" faults=").Append(kv.Value.Count)
                      .Append(" distinctAddr=").Append(kv.Value.Addresses.Count)
                      .Append(" worstRepeat=").Append(worstRepeat)
                      .Append(" @0x").Append(worstAddress.ToString("X8"));
                    // The discriminator, spelled out so the reader does not have to do the division:
                    // demand paging walks forward (many addresses, each once); a stuck fault does not.
                    sb.Append(kv.Value.Addresses.Count == 1 && kv.Value.Count > 1
                        ? "   <- ONE address, refaulting"
                        : "");
                    sb.AppendLine();
                }
                return sb.ToString();
            }
        }
    }
}
