//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define DEBUG_DETAIL

using System.Collections.Generic;

namespace RetroCore.CPU.ND500.Servicer
{
    public sealed partial class Nd500MicrocodeServicer
    {
        /// <summary>Copies blocks between the two sides of the shared memory, and finds the address of a place in a physical segment.</summary>
        private sealed class BlockCopier
        {
            private readonly IServicerHost host;
            private readonly MessageTrail _trail;

            /// <summary>Creates a copier on the shared memory of a host.</summary>
            /// <param name="host">The card or station that owns the shared memory.</param>
            /// <param name="trail">Gets a line when an address cannot be found.</param>
            public BlockCopier(IServicerHost host, MessageTrail trail)
            {
                this.host = host;
                _trail = trail;
            }

            /// <summary>
            /// First offset of the Domain Information Table trap-configuration block inside a PCB.
            /// </summary>
            /// <remarks>
            /// The block runs <c>0x96 ote1</c>, <c>0x9A ote2</c>, <c>0x9E cte1</c>, <c>0xA2 cte2</c>,
            /// <c>0xA6 mte1</c>, <c>0xAA mte2</c>, <c>0xAE temm1</c>, <c>0xB2 temm2</c>,
            /// <c>0xB6 tha</c>, <c>0xBC tos</c>, <c>0xC0 ll</c>, <c>0xC4 hl</c>, ending at
            /// <c>0xC7</c>. <c>0xC8 pia</c> is the first byte past it. Layout confirmed four ways -
            /// see standoff section 115.
            /// </remarks>
            public const uint DitTrapConfigFirstOffset = 0x96;

            /// <summary>
            /// Last offset of the DIT trap-configuration block inside a PCB (inclusive).
            /// </summary>
            public const uint DitTrapConfigLastOffset = 0xC7;

            /// <summary>
            /// Physical base of the Domain Information Table as LEARNED from a physical write into the
            /// trap-configuration block, or 0 when no such write has been seen.
            /// </summary>
            /// <remarks>
            /// The octobus lane cannot declare a DIT base when the CPU is attached, because PHYSRD and
            /// PHYSWR address a SEGMENT plus an offset - the twelve trap-config addresses are offsets,
            /// not physical addresses, and declaring 0 measured <c>THA=0</c> twice. The write handler
            /// resolves the segment, so the base falls out as
            /// <c>resolved destination - offset in segment</c>.
            ///
            /// Consumed by the process bridge on the start path. It is deliberately NOT applied here:
            /// declaring a base changes CPU state, and doing that from inside a mailbox handler would
            /// put a CPU-state change on the copy path.
            /// </remarks>
            public uint ObservedDitBase { get; set; }

            /// <summary>
            /// Number of writes seen landing inside the DIT trap-configuration block.
            /// </summary>
            /// <remarks>
            /// The denominator that tells a learned base from a lucky one. SINTRAN writes twelve
            /// fields (thirteen messages - <c>0xA6</c> is written twice), so a value near that is the
            /// expected reading; 0 means the base was never learned and
            /// <see cref="ObservedDitBase"/> being 0 is meaningless rather than informative - which
            /// matters here, because on this lane the correct base IS 0 and the two cases would
            /// otherwise be indistinguishable.
            /// </remarks>
            public int ObservedDitWrites { get; private set; }

            /// <summary>
            /// DIAGNOSTIC: how many segment-relative copies could not be resolved through the physical
            /// segment table and fell back to a flat address.
            /// </summary>
            /// <remarks>
            /// Any non-zero value means at least one transfer probably landed on the wrong cell. It is
            /// counted rather than thrown because a run must still be readable end to end, but it is
            /// NEVER to be reported as a clean run. [standoff 269]
            /// </remarks>
            public int SegmentRelativeResolveFailures { get; private set; }

            /// <summary>
            /// Ordered record of every octobus physical write that touches a PCB's stack fields
            /// (TOS at 0xBC, LL at 0xC0, HL at 0xC4), with what the three fields hold afterwards.
            /// </summary>
            /// <remarks>
            /// Answers one question a post-mortem PCB dump cannot: a zero TOS may mean SINTRAN never
            /// wrote one, or that it wrote one and a later write cleared it. Those two have different
            /// fixes and the same dump.
            /// </remarks>
            public readonly List<string> PcbStackFieldLog = new List<string>();

            /// <summary>Cap on <see cref="PcbStackFieldLog"/> so a long run cannot grow without bound.</summary>
            private const int PcbStackFieldLogMax = 256;

            /// <summary>Cap on <see cref="CopyLog"/> so a long run cannot grow it without bound.</summary>
            private const int CopyLogMax = 512;

            /// <summary>Backing store for <see cref="CopyLog"/>.</summary>
            private readonly List<string> _copyLog = new();

            /// <summary>
            /// Recent copy-family transfers (DMEMRD/WR, PHYSRD/WR, RESIRD/WR, IMEMWR): direction,
            /// resolved addresses, byte count and the first 32-bit word actually moved.
            /// </summary>
            /// <remarks>
            /// Addresses alone cannot identify WHICH block SINTRAN is touching - recognisable data
            /// (an entry point, a page number, a PSTP) names it at once. Captured inside the copy
            /// rather than from a MessageProcessed subscriber: doing the reads from the callback
            /// crashed the test host twice on 2026-07-28.
            /// </remarks>
            public IReadOnlyList<string> CopyLog => _copyLog;

            /// <summary>
            /// The octobus/B30 whole-family block copy, exactly as the microword copy engine performs it
            /// (RESIWR 015534-015560). Param header (byte-exact vs B30, MailboxCopyTests): addrA @ msg+14
            /// (SC3), addrB @ msg+18 (SC7), byte count @ msg+22 (SC4, rounded UP to 32-bit words). Both
            /// are BYTE addresses in the flat 5MPM window and resolve via Nd500AddressBase - the SAME
            /// resolution the ND-500 side and ResolveMailboxLink use (no word&lt;&lt;1; the D/I/physical/
            /// resident spaces ALIAS in the flat model, so ONE routine serves the whole family).
            ///
            /// DIRECTION is per RD/WR, NOT uniform: addrA(SC3) is always the ND-500/resident/I-space side,
            /// addrB(SC7) always the ND-100/5MPM buffer side. A WRITE-to-ND-500 (DMEMWR/RESIWR/PHYSWR/
            /// IMEMWR) copies buffer(B) -&gt; target(A); a READ-from-ND-500 (DMEMRD/RESIRD/PHYSRD/IMEMRD)
            /// copies target(A) -&gt; buffer(B). Proven by the IMEMWR-then-IMEMRD round-trip. ND-5000
            /// only - the ND500 path keeps its per-MICFU handlers.
            /// </summary>
            public void PerformOctobusBlockCopy(uint msgBase, bool writeToNd500, INd500ProcessHost processHost,
                bool aSideIsSegmentRelative = false)
            {
                ushort aHi = host.ReadNd100Word(msgBase + 14);   // addrA hi (SC3, ND-500/target side)
                ushort aLo = host.ReadNd100Word(msgBase + 16);   // addrA lo
                ushort bHi = host.ReadNd100Word(msgBase + 18);   // addrB hi (SC7, buffer side)
                ushort bLo = host.ReadNd100Word(msgBase + 20);   // addrB lo
                ushort nrbyt = host.ReadNd100Word(msgBase + 22); // byte count (SC4)

                uint aRaw = ((uint)aHi << 16) | aLo;

                // PHYSRD/PHYSWR ARE SEGMENT-RELATIVE ON THIS TRANSPORT TOO. [standoff 269]
                //
                // The message carries a PHYSICAL SEGMENT in MSWMC and an OFFSET INSIDE IT in
                // N500A/N500A_LO - the same words every other member of the copy family uses as a
                // flat address. The B30's own PHYSWR handler at 011453B walks the physical segment
                // table (011460 -> 007771, DP = PSTbase + segment*2) before transferring, so this is
                // the microcode's behaviour and not an ND-500-only convention.
                //
                // MEASURED, both sides, one run: real SINTRAN sends the domain's 256-byte PCB with
                // MSWMC=10 and offset 0, and the CPU's capability walk reads segment 1's capability
                // from PST[10] page 0x1B2 = physical 0x000D9000. Ignoring MSWMC put that PCB at
                // physical 0 - 0xD9000 bytes from where the machine looks for it - so the domain's
                // first instruction fetch died on MM_ZEROCAP with the correct capability (0x000B)
                // sitting in memory the whole time.
                //
                // Sections 161/162 concluded the opposite and wrote it into this comment block. They
                // were reasoning correctly from one unmeasured premise: MSWMC was never printed, and
                // a field nobody reads cannot contradict a story about it.
                //
                // A FAILED RESOLUTION MUST NOT SILENTLY BECOME THE OLD BEHAVIOUR. Falling back to the
                // flat address is exactly the defect this fixes, so it is logged and counted; a
                // transfer that lands somewhere unintended is worth a line in the trace.
                if (aSideIsSegmentRelative)
                {
                    ushort seg = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.MSWMC * 2));
                    if (processHost != null
                        && processHost.TryResolvePhysicalSegment(seg, aRaw, out uint resolved))
                    {
                        aRaw = resolved;
                    }
                    else if (TryResolvePhysicalSegmentAddress(seg, aRaw, out uint resolved2))
                    {
                        // No CPU attached (or it has no table yet) - the servicer's own PST read.
                        aRaw = resolved2;
                    }
                    else
                    {
                        SegmentRelativeResolveFailures++;
                        _trail.NoteMessage($"    SEGMENT-RELATIVE COPY UNRESOLVED seg={seg} off=0x{aRaw:X} "
                            + "- falling back to a FLAT address, which is very likely the wrong cell");
                    }
                }

                uint aByte = host.Nd500AddressBase + aRaw;
                uint bByte = host.Nd500AddressBase + (((uint)bHi << 16) | bLo);
                // WR: buffer(B) -> target(A).  RD: target(A) -> buffer(B).
                uint srcByte = writeToNd500 ? bByte : aByte;
                uint destByte = writeToNd500 ? aByte : bByte;

                // LEARN THE DIT BASE HERE - THIS is the write path the octobus lane actually takes.
                //
                // [standoff 161/162] The same instrumentation was first put in the PHYSWR arm of the
                // MICFU switch and measured pwSeen=0 while the census counted 31B:13. The reason is
                // the generation split at the top of that case: `if (Generation != ND500)` routes the
                // whole copy family HERE, and the segment-relative, PST-walking code below it is the
                // CLASSIC ND-500 path only. Reading and reasoning about that code was reasoning about
                // a handler this lane never executes.
                //
                // AND THE ADDRESSING IS DIFFERENT, which is the part that matters. This path takes
                // addrA as a RAW ND-500 physical byte address (Nd500AddressBase + addrA) - no MSWMC
                // segment, no PST walk. So the twelve trap-config writes at 0x96..0xC7 are physical
                // addresses on this lane, NOT offsets inside a segment, and the DIT base is simply the
                // 256-byte PCB they fall in. Standoff 125 corrected 115 by saying those numbers are
                // segment offsets; that correction is right for the classic PHYSWR arm and does not
                // hold here.
                //
                // Aligning down to the PCB rather than hardcoding 0 keeps this honest if the table is
                // ever placed elsewhere: PCBs are 256 bytes and these offsets sit inside the first one
                // (domain 0 / KDOM), so the containing PCB base IS the DIT base.
                if (writeToNd500 && destByte >= host.Nd500AddressBase)
                {
                    uint nd500Phys = destByte - host.Nd500AddressBase;
                    uint offsetInPcb = nd500Phys & 0xFFu;
                    if (offsetInPcb >= DitTrapConfigFirstOffset && offsetInPcb <= DitTrapConfigLastOffset)
                    {
                        ObservedDitBase = nd500Phys & ~0xFFu;
                        ObservedDitWrites++;
                    }
                }
                // COPY EXACTLY THE BYTES SINTRAN ASKED FOR. NEVER ROUND THE COUNT UP.
                //
                // This used to be `copyBytes = (nrbyt + 3) & ~3` - "round up to full 32-bit words" -
                // which writes up to three bytes PAST the end of the requested block. Standoff 275
                // measured what that costs. SINTRAN issues a 2-byte PHYSWR to offset 0x40 of the
                // domain's PCB, which is pcb_dc[0], the data capability for segment 0. Rounded to 4
                // bytes it also overwrote pcb_dc[1] - the domain's data capability for its OWN data
                // segment - changing it from 0xC00C (write permitted) to 0x000B (DC_WRP clear).
                // Everything after that followed from it: the domain's data segment went read-only,
                // SINTRAN's MON 422B answer could not be stored back into the argument cell, the
                // resulting protection trap latched P1 from the previous process's last instruction,
                // and the restart aimed the domain at the swapper's code, where it page-faulted and
                // parked. One rounded count, four visible symptoms.
                //
                // The count is authoritative: SINTRAN writes a 2-byte capability with a LIVE
                // capability in the next halfword, so the hardware cannot be rounding either.
                uint copyBytes = nrbyt;
                uint whole = copyBytes & ~1u;                    // the full halfwords
                for (uint i = 0; i < whole; i += 2)
                {
                    host.WriteNd100Word(destByte + i, host.ReadNd100Word(srcByte + i));
                }
                if ((copyBytes & 1u) != 0)
                {
                    // Odd trailing byte (SINTRAN does issue nrbyt=1 - the pcb_md/ith byte at 0xBB).
                    // Read-modify-write the containing halfword so the byte NOT covered by the count
                    // survives. Big-endian: an even address is the high byte of its halfword.
                    uint last = whole;
                    ushort srcWord = host.ReadNd100Word(srcByte + last);
                    ushort dstWord = host.ReadNd100Word(destByte + last);
                    bool highHalf = ((destByte + last) & 1u) == 0;
                    ushort merged = highHalf
                        ? (ushort)((srcWord & 0xFF00) | (dstWord & 0x00FF))
                        : (ushort)((dstWord & 0xFF00) | (srcWord & 0x00FF));
                    host.WriteNd100Word(destByte + last, merged);
                }

                // ── PCB STACK-FIELD WATCH ────────────────────────────────────────────────────
                //
                // WHY: the domain's PCB is dumped with TOS=0, LL=0, HL=0 while THA and TEMM in the
                // SAME PCB are correct, so SINTRAN clearly writes the table - the stack fields are
                // the ones that end up zero. ENTS tests `newB + demand >= TOS`, so a zero TOS makes
                // EVERY frame report a stack overflow (87 of them in one run), and the buddy-heap
                // instructions GETB/FREEB read their freelist head at TOS+12 - i.e. at physical 12.
                //
                // "SINTRAN never wrote it" and "SINTRAN wrote it and something later zeroed it" look
                // IDENTICAL in a post-mortem PCB dump, which is the whole reason this records every
                // write that covers the field rather than the final value. Same shape as the copy
                // count in standoff 275: the dump showed the wrong capability, only the ordered
                // writes showed WHICH copy wrote it.
                //
                // pcb_tos is at PCB offset 0xBC, pcb_ll at 0xC0, pcb_hl at 0xC4 (DPA+0x3C/0x40/0x44
                // with DPA = pcb_base + 0x80 - see CpuND500.Domain.cs DIT_TOS_OFFSET = 188 = 0xBC).
                // A 256-byte whole-PCB write covers them too, and that is exactly the write most
                // likely to be undoing the field writes that precede it - so it must be recorded.
                if (writeToNd500 && destByte >= host.Nd500AddressBase && PcbStackFieldLog.Count < PcbStackFieldLogMax)
                {
                    uint wPhys = destByte - host.Nd500AddressBase;
                    uint wOff = wPhys & 0xFFu;
                    uint pcbBase = wPhys & ~0xFFu;
                    // Does [wOff, wOff+copyBytes) intersect [0xBC, 0xC8)?
                    if (wOff < 0xC8u && wOff + copyBytes > 0xBCu)
                    {
                        // Read the three fields BACK from memory after the copy, so the record is what
                        // the PCB now holds, not what this copy thought it was moving.
                        uint fTos = ReadPcbWord32(host, pcbBase + 0xBCu);
                        uint fLl = ReadPcbWord32(host, pcbBase + 0xC0u);
                        uint fHl = ReadPcbWord32(host, pcbBase + 0xC4u);
                        PcbStackFieldLog.Add(
                            $"PHYSWR pcb=0x{pcbBase:X6} off=0x{wOff:X2} n={nrbyt} msg=0x{msgBase:X6} "
                            + $"-> TOS=0x{fTos:X8} LL=0x{fLl:X8} HL=0x{fHl:X8}");
                    }
                }

                // DIAGNOSTIC RING (2026-07-28). Record the operands AND the first 32-bit word moved,
                // captured HERE because the values are already in hand on the thread that owns the
                // copy. An earlier attempt read the same words from inside the MessageProcessed
                // callback in the test harness instead, and CRASHED THE TEST HOST twice - reaching
                // back into MPM from the event callback is not safe. Address-only logging was fine;
                // the payload has to be taken at the source.
                if (_copyLog.Count < CopyLogMax && copyBytes >= 4)
                {
                    uint moved = ((uint)host.ReadNd100Word(destByte) << 16) | host.ReadNd100Word(destByte + 2);
                    _copyLog.Add(
                        $"{(writeToNd500 ? "WR" : "RD")} a=0x{aByte:X6} b=0x{bByte:X6} n={nrbyt} data=0x{moved:X8}");
                }
#if DEBUG_DETAIL
                host.ServicerLog($"MAILBOX octobus block-copy ({(writeToNd500 ? "WR B->A" : "RD A->B")}): "
                    + $"{nrbyt} bytes 0x{srcByte:X} -> 0x{destByte:X}");
#endif
            }

            /// <summary>
            /// Reads one 32-bit big-endian word out of ND-500 physical memory, for the PCB watch.
            /// </summary>
            /// <param name="host">The bus host that owns the shared window.</param>
            /// <param name="nd500Physical">ND-500 physical BYTE address (not an emulator address).</param>
            /// <returns>The 32-bit value.</returns>
            private static uint ReadPcbWord32(IServicerHost host, uint nd500Physical)
            {
                uint b = host.Nd500AddressBase + nd500Physical;
                return ((uint)host.ReadNd100Word(b) << 16) | host.ReadNd100Word(b + 2);
            }

            /// <summary>
            /// Resolves a PHYSRD/PHYSWR (30B/31B) target: the byte address inside a PHYSICAL segment,
            /// found by walking the physical segment table exactly as the microcode does.
            /// </summary>
            /// <remarks>
            /// Microcode `011433B` (PHYSRD) / `011453B` (PHYSWR) are twins:
            ///   011460  AL#20 := segment + segment (halfword) ; JSR 007771
            ///   007771  DP := LARG + AL#20         LARG = the PST base cell
            /// so the PST is indexed by the segment number with HALFWORD entries, and the entry's
            /// page field times the page size is the segment's physical base.
            ///
            /// Measured on the microword lane, which runs this for real during PLACE-DOMAIN:
            ///   R  D la=00035014 w=2 val=0000016C CS=12026    PST base 0x35000, index 0x14/2 = 10
            ///   Wr D la=000B6040 w=2 val=0021C00D CS=11470    0x16C * 2048 = 0xB6000, + offset 0x40
            /// The value written there is a CAPABILITY (0xC00D), i.e. PLACE-DOMAIN installs the
            /// domain's segment capabilities through this path - which is why answering 5ERANSWER
            /// made SINTRAN print NOT KNOWN TRAP and never send a 3START for the domain.
            ///
            /// Returns an ND-500 PHYSICAL byte address; callers add Nd500AddressBase to reach the
            /// ND-100 emulator view (see nd500-address-spaces-cost-a-base).
            /// </remarks>
            /// <param name="physicalSegment">Physical segment number - the PST index.</param>
            /// <param name="offsetInSegment">Byte offset inside that segment.</param>
            /// <param name="physicalByteAddress">Resolved ND-500 physical byte address.</param>
            /// <returns>True when the PST base is known and the entry is present.</returns>
            public bool TryResolvePhysicalSegmentAddress(uint physicalSegment, uint offsetInSegment,
                out uint physicalByteAddress)
            {
                physicalByteAddress = 0;
                if (!host.TryGetPhysicalSegmentTableBase(out uint pstBase) || pstBase == 0)
                {
                    return false;
                }
                // Halfword entries, so index * 2 - the microcode's `segment + segment`.
                uint entryAddress = host.Nd500AddressBase + pstBase + physicalSegment * 2u;
                ushort entry = host.ReadNd100Word(entryAddress);
                // Mode lives in bits 15-14 on the ND500 PST; the page is the remaining 14 bits
                // (see nd500-ND500-mmu-layout). A zero entry means "not present".
                uint page = (uint)(entry & 0x3FFF);
                if (page == 0)
                {
                    return false;
                }
                physicalByteAddress = page * 2048u + offsetInSegment;
                return true;
            }
        }
    }
}
