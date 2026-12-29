//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define DEBUG_DETAIL

using System;
using System.Collections.Generic;

namespace RetroCore.CPU.ND500.Servicer
{
    // The messages that move memory between SINTRAN and the ND-500, one method for each.
    public sealed partial class Nd500MicrocodeServicer
    {
        /// <summary>Reads data memory or a physical segment of the ND-500 into SINTRAN's buffer.</summary>
        /// <param name="msgBase">Byte address of the message.</param>
        /// <param name="micfu">The kind of message.</param>
        /// <returns>False when the message is refused.</returns>
        private bool ReadProcessMemory(uint msgBase, ushort micfu)
        {
            bool understood;
            // Physical-window copy family READ members: on the ND-5000 the B30 microcode copies
            // the ND-500 side (addrA) into the buffer (addrB).
            //
            // DMEMRD IS EXCLUDED FROM THIS SHORTCUT ON EVERY GENERATION. [B12, 2026-09-07]
            //
            // PerformOctobusBlockCopy takes addrA as a RAW ND-500 PHYSICAL byte address
            // (its own remarks say so: "no MSWMC segment, no PST walk"). That is right for
            // the physical-window members. It is WRONG for DMEMRD, whose addrA is a
            // LOGICAL DATA address in the running process's context - which is exactly why
            // the ND500 arm below resolves it with ProcessHost.TryReadDataBytes instead.
            //
            // MEASURED on LED-FORTRAN-A01 over the octobus. SINTRAN services the forwarded
            // MON 50B by asking US to fetch the file-name descriptor for it:
            //   S3SM5 0o63760  STD ,X 7    the ND-500 address -> N500A
            //         0o63765  STA ,X 13   byte count := 4      (SAA 4 just before)
            //         0o63771  STD ,X 11   the ND-100 destination
            //         0o63762  -> 0o63007  send with MICFU := 0o10 = DataMemoryRead
            // and the census shows exactly `10B:2` - one per failing MON 50B. The address
            // posted is 0x08001478, segment 1. Read as a PHYSICAL address that is far
            // outside the 8 MB window, so the copy returned zeros, SINTRAN got a null
            // descriptor pointer, its own validator answered 1053B "SEGMENT NOT
            // MODIFIABLE", and S3SM5 reported the generic 153B. That is B12.
            //
            // The ND500 arm's field layout matches the posting site word for word
            // (N500A=0o7 source, 0o11/0o12 destination, MCNO=0o13 count), so it is the
            // same message on both lanes - only the ADDRESS INTERPRETATION differed.
            if (Generation != Nd500Generation.ND500
                && micfu != (ushort)N5MicroFunction.DataMemoryRead)
            {
                _copier.PerformOctobusBlockCopy(msgBase, writeToNd500: false, ProcessHost,
                    aSideIsSegmentRelative: micfu == (ushort)N5MicroFunction.PhysicalRead);
                understood = true;
            }
            else if (micfu == (ushort)N5MicroFunction.PhysicalRead)
            {
                // ND500 PHYSRD (30B) - the exact mirror of PHYSWR below. Microcode
                // 011433B is 011453B's twin: same PST walk (011440 -> 007771), same
                // field layout, opposite direction (011447 MEM,RD4 and 007546 sending
                // each value back to the ND-100 instead of 011467/011470 fetching it).
                // Sharing TryResolvePhysicalSegmentAddress keeps the two from drifting -
                // splitting 3WREG and 3DEPR is exactly how a deposit came to be lost.
                ushort prSeg = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.MSWMC * 2));
                ushort prOffHi = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N500A * 2));
                ushort prOffLo = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N500A_LO * 2));
                ushort prDstHi = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.STOPR * 2));
                ushort prDstLo = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.NUMPA * 2));
                ushort prBytes = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.MCNO * 2));

                uint prOffset = ((uint)prOffHi << 16) | prOffLo;
                uint prDst = ResolvePhysicalCopyAddress(((uint)prDstHi << 16) | prDstLo);
                if (!_copier.TryResolvePhysicalSegmentAddress(prSeg, prOffset, out uint prSrcNd500))
                {
                    NoteMessage($"    PHYSRD seg={prSeg} DECLINED - no PST entry");
                    return false;
                }

                uint prSrc = host.Nd500AddressBase + prSrcNd500;
                uint prCopy = ((uint)prBytes + 1u) & ~1u;   // whole halfwords, as the loop moves 2 bytes
                for (uint b = 0; b < prCopy; b += 2)
                {
                    host.WriteNd100Word(prDst + b, host.ReadNd100Word(prSrc + b));
                }
                {
                    NoteMessage(
                        $"    PHYSRD seg={prSeg} off=0x{prOffset:X} bytes={prBytes} "
                        + $"ND500 phys 0x{prSrcNd500:X8} -> 0x{prDst:X8}");
                }
                understood = true;
            }
            else if (micfu == (ushort)N5MicroFunction.DataMemoryRead)
            {
                // ND500 DMEMRD (0o10, SINTRAN symbol 3RMED) - read ND-500 DATA memory
                // IN PROCESS CONTEXT into the ND-100 com-buffer.
                //
                // WHY IT MATTERS: MON 50B (OPEN) is NOT in the inline-copy screening set
                // {504B, 511B, 512B} - the ND500 chain ends at 010661 F,POPRET - so the
                // OPEN's FILENAME is never copied inline and SINTRAN must DMA it out of
                // ND-500 data memory with this function. While this was unmodelled we
                // answered 5ERANSWER(4) to every such request, SINTRAN never got the
                // filename, and it re-posted forever: measured 132,042 identical DMEMRD
                // messages on LED-FORTRAN-A01, which is the whole MON 50B stall.
                //
                // FIELD LAYOUT (ND500-MAILBOX-MESSAGE-CATALOG.md, DVIO/NOUTSTR @140627):
                // "the ND-500 logical data address is carried in OSTRA=44 -> copied to
                //  N500A=7, byte count to NRBYT=13", and the ND-100 destination is the
                // com-buffer ABUFA=140, which SINTRAN resolves into N100A at 140675
                // ("*AAX ABUFA-N500A; LDDTX; AAX N100A-ABUFA; STDTX  % ND-100 PHYSICAL ADDR").
                // N100A is a DOUBLE occupying 0o11 AND 0o12 - the same slots that carry
                // STOPR/NUMPA under the stop overlay. THAT IS NOT CORRUPTION: which overlay
                // is live depends on the message KIND, and for a transfer it is N100A.
                // Confirmed against a live stall: N100A=0x00212800 -> byte 0x00425000,
                // inside the MPM window, with NRBYT=4.
                //
                // THE DIFFERENCE FROM PHYSRD ABOVE: PHYSRD is SEGMENT-RELATIVE and walks
                // the physical segment table. DMEMRD is a LOGICAL DATA address in the
                // running process's context, so it must go through the data MMU exactly as
                // the process would see it - hence ProcessHost.TryReadDataBytes rather than
                // TryResolvePhysicalSegmentAddress.
                ushort drSrcHi = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N500A * 2));
                ushort drSrcLo = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N500A_LO * 2));
                ushort drDstHi = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.STOPR * 2));
                ushort drDstLo = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.NUMPA * 2));
                ushort drBytes = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.MCNO * 2));

                uint drSrc = ((uint)drSrcHi << 16) | drSrcLo;
                uint drDst = ResolvePhysicalCopyAddress(((uint)drDstHi << 16) | drDstLo);

                // 5DITN (0o14) SELECTS WHICH DOMAIN CONTEXT RESOLVES THE LOGICAL ADDRESS.
                // Every posting site writes it EXPLICITLY, commented "DEFAULT DIT #0"
                // (RP-P2-N500.NPL:130501 "0=:X.5DITNO"; 137175 / 140667 / 142310 as
                // "*AAX 5DITN-NRBYT; STZTX"). A field that is explicitly defaulted is one
                // that CAN hold something else - DIT == PCB, 256 bytes per domain.
                //
                // TryReadDataBytes resolves against the CURRENTLY RUNNING process, so this
                // is correct only while the request carries DIT 0. That holds at every
                // posting site read so far, but a non-zero DIT would read the WRONG DOMAIN
                // and return PLAUSIBLE BYTES rather than an error - the worst failure shape.
                // So it is checked, not assumed.
                // READ VIA MSWMC ON PURPOSE - IT IS NOT A TYPO. MSWMC and 5DITN are the
                // SAME SLOT 0o14, yet another overlay in this message: on a PHYSWR it is
                // the PHYSICAL SEGMENT, on a DMEMRD/DMEMWR it is the DIT NUMBER. We have
                // now found six unions in this block; do not "fix" this to a DIT-named
                // constant without adding one, and do not assume the two meanings can be
                // read interchangeably.
                ushort drDit = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.MSWMC * 2));
                if (drDit != 0)
                {
                    NoteMessage("    DMEMRD DECLINED - non-default 5DITN=" + drDit);
                    return false;
                }

                // [V] A ZERO BYTE COUNT COMPLETES NORMALLY. IT IS NOT AN ERROR.
                //
                // This was the LINKER-B01 livelock, and it was ours. MEASURED
                // 2026-08-26: 174,493 DMEMRD messages in one run and only 17 serviced -
                // every other one declined with bytes=0, answered 5ERANSWER, and
                // retried forever. Same shape as the MON 50B stall: an unimplemented
                // or refused MICFU is not a quiet gap, it is an infinite retry.
                //
                // The handler at 010010B, read out of CONT-STORE-10611, simply falls
                // through when the count is zero:
                //   010014  AM#26 := f(NRBYT)                   the loop count
                //   010015  LC := AM#26            COND,MZRO    latch "count is zero"
                //   010016  AM#23 := NRBYT AND 3   C,SEQ JMP 010022
                //                                  <- zero SKIPS the 4-byte loop
                //   010022  AM#23 AND 2            COND,MZRO    zero
                //   010023  AM#23 AND 1            C,SEQ JMP 010027
                //                                  <- zero SKIPS the 2/1-byte tails
                //   010027  C,SEQ JMP 011405       <- THE NORMAL COMPLETION
                // 011405B is the answer path (AL#20 := AM#12 ...), NOT the illegal
                // catch-all at 007740B. So the hardware copies nothing and answers OK.
                // DMEMWR at 010040B is built the same way and exits the same place.
                //
                // Declining it was reasoning from "a zero-length transfer is
                // meaningless, so the request must be malformed". The microcode does not
                // agree, and the microcode is the specification.
                if (drBytes == 0)
                {
                    NoteMessage("    DMEMRD zero NRBYT - nothing to copy, answering OK (010016B/010023B skip to 011405B)");
                    return true;   // explicit: the hardware ANSWERS a zero-length transfer
                }

                if (ProcessHost == null || drDst == 0
                    || drBytes > InlineBufferMaxBytes)
                {
                    // Decline rather than guess. A silently wrong buffer changes the
                    // program's CONTROL FLOW, not just its text - measured on the inline
                    // path - so an unserviceable request must stay visibly unserviced.
                    NoteMessage($"    DMEMRD DECLINED src=0x{drSrc:X8} dst=0x{drDst:X8} bytes={drBytes}");
                    return false;
                }

                // FIRST THREE AND LAST THREE, NEVER ALL OF THEM.
                //
                // A livelock makes this the hottest path in the run: LINKER-B01 issued
                // 173,141 DMEMRDs, one per swapper announce, and logging each would be
                // another 300 MB trail. But the question needs only the ENDS - if the
                // source address is identical across all of them the swapper is stuck on
                // one pointer; if it walks, the swapper believes it is progressing and
                // something downstream discards the result. Those need different fixes
                // and three samples at each end distinguish them.
                _dataReads.NoteDmemrd(drSrc, drDst, drBytes);

                // NEWCNTXT first [V MSG_DMEMRD 015336]: the address is logical in the process
                // the message NAMES. A false return is logged by the host and the read goes
                // on as before, because declining a 3RMED is an error answer to SINTRAN.
                ProcessHost.TryLoadNamedProcess(host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.X5CPU * 2)));

                byte[] drBuf = new byte[drBytes];
                if (!ProcessHost.TryReadDataBytes(drSrc, drBuf, drBytes))
                {
                    // A PAGE NOT IN MEMORY is a page fault for SINTRAN to serve, not a
                    // plain error: write the 46B record and answer 5ERANSWER, so
                    // DECOERRMESS starts the swapper and sends this message again
                    // (MP-P2-N500.NPL 135240-135367, 135654-135670). See NoteDmemPageFault.
                    if (NoteDmemPageFault(msgBase, "DMEMRD", drSrc, drBytes, isWrite: false))
                    {
                        return false;
                    }
                    NoteMessage($"    DMEMRD src=0x{drSrc:X8} bytes={drBytes} - data read FAILED");
                    return false;
                }

                // VALUE SINTRAN ACTUALLY READS from ND-500 memory (ND500_MSGLOG=1). The
                // src address alone (NoteDmemrd above) says WHERE SINTRAN read; this says
                // WHAT it got. Needed to catch a MON arg-block SINTRAN reads from the wrong
                // ND-500 address (the CONVERT-DOM 412B AccessType case, 2026-09-12): if the
                // AccessType byte SINTRAN reads for the connect is not 3 (uninitialized),
                // real SINTRAN treats the segment as file-backed and never stamps its pages
                // 0o75/0o76 -> the output never grows. The full-byte hex here vs where the
                // program actually wrote the arg tells whether the arg pointer is off.
                if (_msgLogAll)
                {
                    var drHex = new System.Text.StringBuilder(drBytes * 3);
                    for (int bi = 0; bi < drBytes && bi < 32; bi++)
                        drHex.Append(drBuf[bi].ToString("X2")).Append(' ');
                    System.Console.WriteLine($"[DMEMRD-VAL] SINTRAN read src=0x{drSrc:X8} bytes={drBytes} = {drHex}");
                }

                // SHOW THE BYTES for the small LOW-SEGMENT transfers - these are the
                // string arguments SINTRAN fetches for a forwarded MON (a filename, a
                // MON 317B UECOM command). NC-A06's UECOM came back '"" AMBIGUOUS FILE
                // NAME' twice and only the ND-100 side could say what text it received;
                // this line is that answer. Low segment + <=256 bytes keeps it to a few
                // dozen lines per run (53 DMEMRDs in the NC-A06 compile). [2026-09-09]
                if (drSrc < 0x1000 && drBytes <= 256)
                {
                    var ascii = new System.Text.StringBuilder(drBytes);
                    for (int bi = 0; bi < drBytes; bi++)
                    {
                        byte bb = drBuf[bi];
                        ascii.Append(bb >= 0x20 && bb < 0x7F ? (char)bb : '.');
                    }
                    NoteMessage($"    DMEMRD src=0x{drSrc:X8} bytes={drBytes} text=\"{ascii}\"");
                }

                // Big-endian halfword pack, matching every other ND-100 copy in this file.
                //
                // ODD NRBYT: PRESERVE THE BYTE WE WERE NOT ASKED TO WRITE. The naive pack
                // (low byte = 0 on the final iteration) writes a WHOLE halfword and so
                // zeroes one byte of ND-100 memory OUTSIDE the requested range. Nothing
                // asked us to touch it and it belongs to whoever owns that buffer.
                //
                // Can NRBYT be odd? The posting sites are mixed: 137172 (A:=34) and
                // 136411 (A:=400) are even constants, but 142304 (A:=D, the XMSG message
                // buffer length) and 130477 (X.5FYLLE) are VARIABLE - and a filename or
                // message length is not obliged to be even. LED measured 4, so this has
                // not bitten yet; it would show up as a neighbouring byte silently zeroed.
                //
                // THE ISA DOES NOT FORCE HALFWORD GRANULARITY - do not revert this on the
                // assumption that it does. MEMNBY (bits 94-93, width 2) is an explicit
                // BYTE COUNT, "number of bytes minus one": 0->1 byte, 1->2, 2->3, 3->4.
                // So MEM,WR1 writes EXACTLY ONE BYTE and a handler that wants byte-exact
                // behaviour has the instruction to do it. (microcode-500-def.json, verified
                // against ND-30.013.02 Appendix A.)
                //
                // [V] AND THE REAL HANDLER DOES EXACTLY THIS. The ND500 MICFU dispatch
                // table is at 007636 (index = MICFU, reached by the JMPREL at 007635):
                //   007646/ JMP 10010   = 0o10 DMEMRD
                //   007647/ JMP 10040   = 0o11 DMEMWR
                // (confirmed by the two entries we already knew: 007636+0o30 -> 011433
                // PHYSRD and 007636+0o31 -> 011453 PHYSWR.)
                //
                // DMEMRD @010010, read out of the image:
                //   010016  ALU,AND ... B,AM#20 D,AM#23 ... 3     count AND 3 = REMAINDER
                //   010017  MEM,RD1 MEMNBY=3 ... 4                main loop, 4 bytes
                //   010021  C,SEQ NEXT F,JMP 10017                loop back
                //   010024  MEM,RD1 MEMNBY=1 ... 4                2-byte tail
                //   010030  MEM,RD1 ... 4                         MEMNBY absent = 0 = 1 BYTE
                // DMEMWR @010040 is symmetric, with MEM,WR1 at 010062.
                //
                // So the hardware masks the count with 3 and emits a ONE-BYTE transfer for
                // an odd tail. IT NEVER TOUCHES A BYTE OUTSIDE THE REQUEST. Read-modify-
                // write is FAITHFUL, not merely safe - and rounding up to whole halfwords
                // would be the actual DIVERGENCE. That is the change someone might make
                // "for consistency" with the PHYSRD arm above, which rounds because its
                // count is a fixed word inside the loop; do not carry that convention here.
                for (int di = 0; di < drBytes; di += 2)
                {
                    ushort hw;
                    if (di + 1 < drBytes)
                    {
                        hw = (ushort)((drBuf[di] << 8) | drBuf[di + 1]);
                    }
                    else
                    {
                        // Odd tail: keep the existing low byte instead of zeroing it.
                        ushort existing = host.ReadNd100Word(drDst + (uint)di);
                        hw = (ushort)((drBuf[di] << 8) | (existing & 0x00FF));
                    }
                    host.WriteNd100Word(drDst + (uint)di, hw);
                }

                NoteMessage($"    DMEMRD src=0x{drSrc:X8} bytes={drBytes} -> ND-100 0x{drDst:X8}");

                // READ BACK what the ND-100 now holds for the small low-segment transfers
                // (the same ones whose ND-500 text is dumped above): the first 16 words as
                // octal + ASCII, through the same ReadNd100Word the write used. "The text
                // was in the dump" says what we copied FROM; this says what SINTRAN will
                // read. Verify the memory, not the log. [2026-09-09]
                if (drSrc < 0x1000 && drBytes <= 256)
                {
                    var rb = new System.Text.StringBuilder(160);
                    var rbAscii = new System.Text.StringBuilder(32);
                    int rbWords = System.Math.Min(16, (drBytes + 1) / 2);
                    for (int wi = 0; wi < rbWords; wi++)
                    {
                        ushort w = host.ReadNd100Word(drDst + (uint)(wi * 2));
                        rb.Append(System.Convert.ToString(w, 8).PadLeft(6, '0')).Append(' ');
                        char c1 = (char)(w >> 8), c2 = (char)(w & 0xFF);
                        rbAscii.Append(c1 >= ' ' && c1 < (char)0x7F ? c1 : '.');
                        rbAscii.Append(c2 >= ' ' && c2 < (char)0x7F ? c2 : '.');
                    }
                    NoteMessage($"    DMEMRD readback ND-100 0x{drDst:X8}: {rb}\"{rbAscii}\"");
                }
                understood = true;
            }
            else
            {
                understood = false;   // IMEMRD and friends still unmodelled on ND500
            }
            return understood;
        }

        /// <summary>Writes SINTRAN's buffer into data memory, a physical segment or instruction memory of the ND-500.</summary>
        /// <param name="msgBase">Byte address of the message.</param>
        /// <param name="micfu">The kind of message.</param>
        /// <returns>False when the message is refused.</returns>
        private bool WriteProcessMemory(uint msgBase, ushort micfu)
        {
            bool understood;
            // DMEMWR IS EXCLUDED FROM THIS SHORTCUT ON EVERY GENERATION - the write
            // mirror of the B12 rule on DMEMRD above. [2026-09-09, ND5000UC corpus707]
            //
            // PerformOctobusBlockCopy takes addrA as a RAW ND-500 PHYSICAL byte address.
            // DMEMWR's addrA is a LOGICAL DATA address in the running process's context
            // (RP-P2-N500.NPL 130475: `AD:=X.ISTRA=:X.N500ADR`), so it has to go through
            // the process's data MMU, which is what the ND500 arm below does with
            // ProcessHost.TryWriteDataBytes.
            //
            // MEASURED on NC-A06 over the octobus. NC reads its command line one byte at a
            // time with MON 503B (device 0, MaxNo 1, destination byte at logical 0x27F).
            // SINTRAN's terminal-input mover XIBMOVE (RP-P2-N500.NPL 130470-130506, the
            // MIFLAG-without-WSMC branch) delivers each byte as a 3WMED = DMEMWR with
            // N500ADR = 0x27F, NRBYT = 1, then INSMONCO sends the 3MONCO restart with
            // NOCHRET = 1. The census showed 11B:6 and 503B:6 - one per call - while the
            // process's byte at 0x27F (physical 0x7FA27F through its own mapping) never
            // changed: the copy had landed at PHYSICAL 0x27F. NC kept reading 0x3A and
            // called 503B forever; the `NC:` prompt never printed on any run since the
            // ladder existed.
            if (Generation != Nd500Generation.ND500
                && micfu != (ushort)N5MicroFunction.DataMemoryWrite)
            {
                _copier.PerformOctobusBlockCopy(msgBase, writeToNd500: true, ProcessHost,
                    aSideIsSegmentRelative: micfu == (ushort)N5MicroFunction.PhysicalWrite);
                understood = true;
            }
            else
            {
                // ND500 PHYSWR (31B): a SEGMENT-RELATIVE, PST-WALKED write.
                //
                // NOT the 13B/14B raw-physical copy. Microcode 011453B walks the physical
                // segment table (011460 -> 007771, DP = PSTbase + segment*2) and then
                // transfers, 2 bytes per iteration (011470 MEM,WR2 ... LCDECR).
                //
                // Field mapping, taken from a REAL transfer on the microword lane rather
                // than assumed from the 13B/14B layout:
                //   R  D la=00035014 w=2 val=0000016C  PST index 10 -> the message's
                //                                      MSWMC field reads 000A = 10
                //   Wr D la=000B6040 w=2 val=0021C00D  0x16C*2048 = 0xB6000, offset 0x40
                //   ANSWER MCNO=0002                   and the write was 2 bytes
                // so: MSWMC = physical segment, N500A/N500A_LO = offset in segment,
                // STOPR/NUMPA = the ND-100 buffer word address, MCNO = byte count.
                // The value landing there is a capability (0xC00D), i.e. PLACE-DOMAIN
                // installs the domain's segment capabilities through this path.
                if (micfu != (ushort)N5MicroFunction.PhysicalWrite)
                {
                    if (micfu != (ushort)N5MicroFunction.DataMemoryWrite)
                    {
                        // IMEMWR (0o35 / 3WMEP) and its read twin 3RMEP appear exactly
                        // TWICE in the NPL we hold, both inside the DECOERRMESS legal-MICFU
                        // list at 135245-135257 - NOTHING POSTS EITHER. Left unmodelled
                        // deliberately, not by oversight. [D: a poster in an NPL file we do
                        // not hold would not appear in that sweep.]
                        return false;
                    }

                    // ND500 DMEMWR (0o11, SINTRAN symbol 3WMED) - the WRITE mirror of the
                    // DMEMRD arm above: ND-100 com-buffer -> ND-500 LOGICAL data memory, in
                    // process context.
                    //
                    // This is what a program hits AFTER a successful OPEN. 3WMED has FOUR
                    // posting sites (130504, 137210, 143105 and the 5MPM path) on file-write
                    // and terminal-output paths, whereas the IMEM pair has none - so this is
                    // the mirror of the DMEMRD bug and the next one LED reaches.
                    //
                    // FIELD CONTRACT, stated plainly at RP-P2-N500.NPL:130470-130506:
                    //   130474  AD=:X.N100ADR % 5MPM BYTE ADDR OF DATA BUFFER -> N100A 0o11-0o12
                    //   130475  AD:=X.ISTRA=:X.N500ADR % ND-500 LOGICAL addr  -> N500A 0o7-0o10
                    //   130477  X.5FYLLE=:X.NRBYT % NUMBER OF BYTES           -> NRBYT 0o13
                    //   130501  0=:X.5DITNO      % DEFAULT DIT #0             -> 5DITN 0o14
                    //   130504  3WMED=:X.MICFUNC % WRITE DATA BUFFER TO ND-500
                    // ISTRA=0o46 is the inbound twin of OSTRA=0o44 on the read side.
                    //
                    // NOT a PHYSWR mirror: PHYSWR is segment-relative and PST-walked; this is
                    // a LOGICAL address in process context, so it goes through the data MMU.
                    ushort dwDstHi = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N500A * 2));
                    ushort dwDstLo = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N500A_LO * 2));
                    ushort dwSrcHi = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.STOPR * 2));
                    ushort dwSrcLo = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.NUMPA * 2));
                    ushort dwBytes = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.MCNO * 2));
                    ushort dwDit = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.MSWMC * 2));

                    uint dwDst = ((uint)dwDstHi << 16) | dwDstLo;
                    // THE SHIFT INSIDE ResolvePhysicalCopyAddress IS LOAD-BEARING AND THE
                    // NPL COMMENT IS LOOSE. 130474 says "5MPM BYTE ADDR OF DATA BUFFER",
                    // but the value is a WORD address and ND500 doubles it. Proven twice:
                    // the live CNVWADR value 0x00212800 x2 = byte 0x00425000, inside the MPM
                    // window, whereas read as a byte address 0x212800 is BELOW the window
                    // base 0x420000 - impossible, not merely wrong; and the same shift is
                    // what makes the measured DMEMRD work. Do not remove it to match the
                    // comment in the listing.
                    uint dwSrc = ResolvePhysicalCopyAddress(((uint)dwSrcHi << 16) | dwSrcLo);

                    // ZERO NRBYT COMPLETES NORMALLY HERE TOO - same reason as DMEMRD.
                    // DMEMWR at 010040B is the mirror of 010010B: 010045B latches
                    // "count is zero", 010046B skips the 4-byte loop, 010052B skips the
                    // tails, and 010057B jumps to the SAME normal completion at 011405B.
                    // Kept separate from the malformed-request guard below so the two
                    // reasons cannot be merged back together by someone tidying up.
                    if (dwBytes == 0 && dwDit == 0)
                    {
                        NoteMessage("    DMEMWR zero NRBYT - nothing to copy, answering OK (010046B/010052B skip to 011405B)");
                        return true;   // explicit: the hardware ANSWERS a zero-length transfer
                    }

                    // DECLINING IS THE CORRECT ANSWER HERE - DO NOT ADD A BLOCK-COPY
                    // FALLBACK. With no ProcessHost there is no context to translate
                    // through, so the only thing a fallback could do is write to the
                    // RAW PHYSICAL address, which is the write half of defect B12 and
                    // is exactly the bug described in the big comment above (NC-A06's
                    // byte landing at physical 0x27F, the `NC:` prompt never printing).
                    // An error answer that says "I cannot do this" is the honest result.
                    // Pinned from the other side by MailboxCopyTests
                    // .Dmemwr_WithNoProcessContext_ServicerRefusesInsteadOfCopyingPhysically
                    // in the ND5000 package; if that test fails, fix the TEST, not this.
                    if (ProcessHost == null || dwSrc == 0
                        || dwBytes > InlineBufferMaxBytes || dwDit != 0)
                    {
                        NoteMessage("    DMEMWR DECLINED bytes=" + dwBytes + " dit=" + dwDit);
                        return false;
                    }

                    byte[] dwBuf = new byte[dwBytes];
                    for (int wi = 0; wi < dwBytes; wi += 2)
                    {
                        ushort hw = host.ReadNd100Word(dwSrc + (uint)wi);
                        dwBuf[wi] = (byte)(hw >> 8);
                        if (wi + 1 < dwBytes) { dwBuf[wi + 1] = (byte)(hw & 0xFF); }
                    }

                    // NEWCNTXT first, as on the read side: the destination is logical in
                    // the process the message names.
                    ProcessHost.TryLoadNamedProcess(host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.X5CPU * 2)));

                    if (!ProcessHost.TryWriteDataBytes(dwDst, dwBuf, dwBytes))
                    {
                        // The same as the read side: a page not in memory goes to
                        // SINTRAN's swapper as a 46B record (MP-P2-N500.NPL 135240-135367).
                        if (NoteDmemPageFault(msgBase, "DMEMWR", dwDst, dwBytes, isWrite: true))
                        {
                            return false;
                        }
                        NoteMessage("    DMEMWR data write FAILED bytes=" + dwBytes);
                        return false;
                    }

                    // The address and the first byte are in the note on purpose: corpus707
                    // needed a second run just to learn WHERE a one-byte write went.
                    NoteMessage($"    DMEMWR -> ND500 logical 0x{dwDst:X8} bytes={dwBytes}"
                        + $" first=0x{dwBuf[0]:X2} from 0x{dwSrc:X8}");
                    return true;
                }

                ushort pwSeg = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.MSWMC * 2));
                ushort pwOffHi = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N500A * 2));
                ushort pwOffLo = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N500A_LO * 2));
                ushort pwSrcHi = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.STOPR * 2));
                ushort pwSrcLo = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.NUMPA * 2));
                ushort pwBytes = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.MCNO * 2));

                uint pwOffset = ((uint)pwOffHi << 16) | pwOffLo;
                uint pwSrc = ResolvePhysicalCopyAddress(((uint)pwSrcHi << 16) | pwSrcLo);
                // COUNTED AT THE POINT OF MEASUREMENT, not filtered out of MessageLog
                // afterwards - that log is bounded and a run's watchdog traffic spends the
                // budget, so the entries you want are the ones evicted. [standoff 160]
                PhysWrSeen++;
                LastPhysWrSegment = pwSeg;
                LastPhysWrOffset = pwOffset;

                if (!_copier.TryResolvePhysicalSegmentAddress(pwSeg, pwOffset, out uint pwDestNd500))
                {
                    PhysWrDeclined++;
                    NoteMessage($"    PHYSWR seg={pwSeg} DECLINED - no PST entry");
                    return false;
                }

                LastPhysWrDest = pwDestNd500;

                uint pwDest = host.Nd500AddressBase + pwDestNd500;
                // The microcode moves 2 bytes per iteration and counts down with LCDECR,
                // so an odd byte count rounds up to a whole halfword.
                uint pwCopy = ((uint)pwBytes + 1u) & ~1u;
                for (uint b = 0; b < pwCopy; b += 2)
                {
                    host.WriteNd100Word(pwDest + b, host.ReadNd100Word(pwSrc + b));
                }
                // LEARN THE DIT BASE FROM THE WRITE ITSELF [standoff sections 160/161].
                //
                // The DIT base cannot be declared when the CPU is attached, and that is not
                // an oversight: PHYSRD/PHYSWR carry a SEGMENT in MSWMC and an OFFSET in
                // N500A, so the twelve trap-config addresses 0x96..0xC7 are offsets INSIDE
                // a physical segment, not physical addresses. Declaring 0 at attach time
                // was tried and measured THA=0 a second time (section 115, corrected 125).
                //
                // But this handler has just resolved the very thing that was missing. The
                // segment's physical base is (resolved destination - offset in segment),
                // and offsets 0x96..0xC7 all sit inside the FIRST 256-byte PCB, so that
                // base IS the DIT base (domain 0 / KDOM starts at it).
                //
                // WHY IT IS SAFE TO USE AT START: the arrival order is now measured, not
                // assumed - cache-clear, then thirteen PHYSWR, THEN 3START, then 3MONCO.
                // Every trap-config field is in memory before the process starts, so a
                // base learned here is available to the start path.
                //
                // Recorded, never acted on here. Declaring a base is a CPU-state change and
                // belongs on the start path, where the bridge does it.
                if (pwOffset >= BlockCopier.DitTrapConfigFirstOffset && pwOffset <= BlockCopier.DitTrapConfigLastOffset
                    && pwDestNd500 >= pwOffset)
                {
                    _copier.ObservedDitBase = pwDestNd500 - pwOffset;
                }

                {
                    NoteMessage(
                        $"    PHYSWR seg={pwSeg} off=0x{pwOffset:X} bytes={pwBytes} "
                        + $"src=0x{pwSrc:X8} -> ND500 phys 0x{pwDestNd500:X8}");
                }
                understood = true;
            }
            return understood;
        }

        /// <summary>Copies resident ND-500 memory into SINTRAN's buffer.</summary>
        /// <param name="msgBase">Byte address of the message.</param>
        /// <returns>False when the message is refused.</returns>
        private bool ReadResident(uint msgBase)
        {
            // Octobus/B30: RESIRD copies the ND-500 side (addrA) into the buffer (addrB) - a
            // READ. The ND500 per-side src/dest split below is the 3022 convention.
            if (Generation != Nd500Generation.ND500)
            {
                _copier.PerformOctobusBlockCopy(msgBase, writeToNd500: false, ProcessHost);
                return true;
            }
            // 13B = MSG_RESIRD, a PURE BLOCK COPY (microcode-verified [V], lossless
            // B30 listing - MICROCODE-ANSWER-INIT-SAMSON-AND-13B-2026-07-17.md):
            //   source    = ND-500 address, 32-bit word at offsets 7-10B (hi,lo)
            //   dest      = physical (MMS) address, 32-bit word at offsets 11B-12B
            //   byte count= halfword at offset 13B (microcode rounds up to words)
            // No content generation, no validation - the microcode just reads back
            // whatever is in ND-500 memory. Live-traced request: src=0,
            // dest=word 0x212400, NRBYT=4000B (2048 bytes). ND-500 address 0
            // = the MPM window start (MEM-CONF: ND-100 page 4100B).
            ushort srcHi = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N500A * 2));    // off 7
            ushort srcLo = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N500A_LO * 2)); // off 10B
            ushort destHi = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.STOPR * 2));   // off 11B
            ushort destLo = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.NUMPA * 2));   // off 12B
            ushort nrbyt = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.MCNO * 2));     // off 13B

            uint srcNd500 = ((uint)srcHi << 16) | srcLo;          // ND-500 byte address
            uint srcByte = host.Nd500AddressBase + srcNd500;      // ND-500 addr 0 = window start
            uint destByte = ResolvePhysicalCopyAddress(((uint)destHi << 16) | destLo); // MMS side
#if DEBUG_DETAIL
            // Content diagnostic: what the ND-100 will get back. If SINTRAN rejects
            // the answer, these words ARE the evidence (all-zero source = the content
            // was never placed / was placed via a path the emulator dropped).
            host.ServicerLog($"MAILBOX 13B ResidentRead: {nrbyt} bytes ND500@0x{srcNd500:X} -> ND100 word 0x{((uint)destHi << 16) | destLo:X6}"
                + $"; src[0..7]={DumpWords(srcByte, 8)} destBefore[0..7]={DumpWords(destByte, 8)}");
#endif
            // Copy length: the microcode rounds the byte count UP to full
            // 32-bit words (MSG_RESIRD word loop, count = (nrbyt+3)>>2 -
            // MICROCODE-ANSWER-INIT-SAMSON-AND-13B doc [V]; the pre-S1 loop
            // floored to 16-bit words and diverged on the tail bytes -
            // octobus contract-review flag (d)).
            uint copyBytes = ((uint)nrbyt + 3u) & ~3u;
            for (uint i = 0; i < copyBytes; i += 2)
            {
                host.WriteNd100Word(destByte + i, host.ReadNd100Word(srcByte + i));
            }
            return true;
        }

        /// <summary>Copies SINTRAN's buffer into resident ND-500 memory.</summary>
        /// <param name="msgBase">Byte address of the message.</param>
        /// <returns>False when the message is refused.</returns>
        private bool WriteResident(uint msgBase)
        {
            // Octobus/B30: RESIWR copies the buffer (addrB) into the ND-500 side (addrA) - a
            // WRITE; route through the shared engine so the whole family is one path.
            if (Generation != Nd500Generation.ND500)
            {
                _copier.PerformOctobusBlockCopy(msgBase, writeToNd500: true, ProcessHost);
                return true;
            }
            // 14B = MSG_RESIWR, exact mirror of 13B (microcode-verified [V], same doc):
            //   dest      = ND-500 address, 32-bit word at offsets 7-10B (hi,lo)
            //   source    = physical (MMS) address, 32-bit word at offsets 11B-12B
            //   byte count= halfword at offset 13B
            // Previously this engine DROPPED 14B silently (unknown MICFU -> 5ERANSWER);
            // if SINTRAN places content via 14B that a later 13B verifies, that drop
            // is fatal - hence implemented as the copy the microcode performs.
            ushort destHi = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N500A * 2));    // off 7
            ushort destLo = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N500A_LO * 2)); // off 10B
            ushort srcHi = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.STOPR * 2));     // off 11B
            ushort srcLo = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.NUMPA * 2));     // off 12B
            ushort nrbyt = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.MCNO * 2));      // off 13B

            uint destNd500 = ((uint)destHi << 16) | destLo;       // ND-500 byte address
            uint destByte = host.Nd500AddressBase + destNd500;    // ND-500 addr 0 = window start
            uint srcByte = ResolvePhysicalCopyAddress(((uint)srcHi << 16) | srcLo); // MMS side
            ResiwrLog.Add((destNd500, nrbyt));  // DIAGNOSTIC: record where the image lands (D4 swapper mapping)
#if DEBUG_DETAIL
            host.ServicerLog($"MAILBOX 14B ResidentWrite: {nrbyt} bytes ND100 word 0x{((uint)srcHi << 16) | srcLo:X6} -> ND500@0x{destNd500:X}"
                + $"; src[0..7]={DumpWords(srcByte, 8)}");
#endif
            // Round UP to full 32-bit words, mirroring 13B (see comment there).
            uint copyBytes = ((uint)nrbyt + 3u) & ~3u;
            for (uint i = 0; i < copyBytes; i += 2)
            {
                host.WriteNd100Word(destByte + i, host.ReadNd100Word(srcByte + i));
            }
            return true;
        }
    }
}
