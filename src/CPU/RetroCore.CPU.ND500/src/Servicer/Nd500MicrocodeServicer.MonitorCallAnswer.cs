//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.CPU.ND500.Servicer
{
    // The steps of the answer to a process that stopped for a monitor call, in the order they are done.
    public sealed partial class Nd500MicrocodeServicer
    {
        /// <summary>Notes a call that connects a file as a segment, and starts the memory trace for it when asked for.</summary>
        /// <param name="monNumber">Number of the monitor call.</param>
        /// <param name="argCount">Number of arguments.</param>
        /// <param name="argValues">Value of each argument.</param>
        /// <param name="answerInPlace">True when the message is answered here.</param>
        private void TraceConnectCall(ushort monNumber, uint argCount, uint[] argValues, bool answerInPlace)
        {
            // ENTRY PROBE for the 412B FSCNT connect [2026-09-12]: confirms whether the forwarded
            // 412B even reaches this MOCALL-record builder. If this fires but [FSCNT-REC] (after the
            // arg loop) does not, an early return between (msgBase==0) ate it; if NEITHER fires, the
            // forwarded 412B is delivered by a DIFFERENT path than AnswerMonitorCallStop and the
            // record SINTRAN-100 reads is built elsewhere. Either way it localises where the connect's
            // AccessType is (or isn't) conveyed to SINTRAN-100.
            if (monNumber == 0x10A)
            {
                // Device-level log, like every other servicer line (was a bare Console.WriteLine
                // that filled the console on every editor start). No environment variable.
                host.ServicerLog($"[FSCNT-ENTRY] AnswerMonitorCallStopLocked MON 412B argc={argCount} answerInPlace={answerInPlace}");
                // Arm the full shared-memory read+write trace for the connect window (forward -> the
                // 3MONCO answer, disarmed in the MonitorCallContinue case). Captures everything
                // SINTRAN's connect handler touches in shared memory. [Ronny 2026-09-12]
                //
                // FILTER TO AccessType=3 (the UNINITIALIZED output connect): the convert issues
                // several 412B connects (the source at AccessType 0, the output at AccessType 3);
                // only the output connect is the one that must populate seg9's growable index. arg[2]
                // is the AccessType (byte-verified via [FSCNT-REC]: source val=0, output val=3), and
                // argValues[2] is its value. Arming only for ==3 keeps the ring on the connect that
                // matters instead of diluting it with the source connect's window.
                bool _isUninitConnect = argValues != null && argValues.Length > 2 && argValues[2] == 3;
                if (_monWinTraceEnabled && _isUninitConnect)
                {
                    host.SetMonWindowMpmTrace(true);
                    _monWinTraceArmed = true;
                    System.Console.WriteLine("[MONWIN] armed MPM read+write trace for the 412B AccessType=3 (output) connect window");
                }
            }
        }

        /// <summary>Writes why the process stopped, where, and with which call.</summary>
        /// <param name="msgBase">Byte address of the message.</param>
        /// <param name="savedP">Where the process goes on.</param>
        /// <param name="monNumber">Number of the monitor call.</param>
        /// <param name="argCount">Number of arguments.</param>
        private void WriteStopRecord(uint msgBase, uint savedP, ushort monNumber, uint argCount)
        {
            // Saved P at HW 7-8 (the N500A slot - carver R2: SINTRAN never reads
            // it at stop time, but the slot is written like the microcode does)
            host.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.N500A * 2), (ushort)(savedP >> 16));
            host.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.N500A_LO * 2), (ushort)(savedP & 0xFFFF));

            // BEFORE/AFTER TRACE OF THE STOP-RECORD TRIPLE. [2026-08-25]
            //
            // "our write landed in the wrong slots" and "our write never landed, so these are
            // LEFTOVERS from an earlier stop" produce an IDENTICAL after-the-fact table, and a
            // cpu-stat baseline cannot separate them either (a clean row is equally consistent
            // with correct placement and with the previous stop having left the right values).
            // Reading the three slots immediately before and after THIS write separates them
            // without injecting poison values, i.e. without mutating the machine to measure it:
            //   all three change to what we wrote -> we write correctly; look downstream
            //   some unchanged                    -> that slot is never written by us; leftovers
            //   our value appears one slot over    -> genuine off-by-one, and the direction shows
            //
            // Measured symptom that prompted this: LED MON 50B argc=4 should give
            // STOPR=1 NUMPA=4 MCNO=0x28, and the message reads STOPR=0x0021 NUMPA=0x2800
            // MCNO=0x0004 - every value present, none in its own slot, and no single shift
            // transform fits all three.
            ushort beforeStopr = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.STOPR * 2));
            ushort beforeNumpa = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.NUMPA * 2));
            ushort beforeMcno = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.MCNO * 2));

            host.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.STOPR * 2), 1);              // MOCALL
            host.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.NUMPA * 2), (ushort)argCount);
            host.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.MCNO * 2), monNumber);

            StopRecordTrace = "STOP-REC @0x" + msgBase.ToString("X8")
                + " want STOPR=1 NUMPA=0x" + argCount.ToString("X4") + " MCNO=0x" + monNumber.ToString("X4")
                + " | before " + beforeStopr.ToString("X4") + "/" + beforeNumpa.ToString("X4") + "/" + beforeMcno.ToString("X4")
                + " | after " + host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.STOPR * 2)).ToString("X4")
                + "/" + host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.NUMPA * 2)).ToString("X4")
                + "/" + host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.MCNO * 2)).ToString("X4");
        }

        /// <summary>Notes the answer in the list of answers, before the arguments are written.</summary>
        /// <param name="msgBase">Byte address of the message.</param>
        /// <param name="monNumber">Number of the monitor call.</param>
        /// <param name="argCount">Number of arguments.</param>
        /// <param name="argAddresses">Address of each argument, 0 for an unused one.</param>
        /// <param name="argValues">Value of each argument.</param>
        private void LogMonitorCallAnswer(uint msgBase, ushort monNumber, uint argCount, uint[] argAddresses, uint[] argValues)
        {
            // DIAGNOSTIC [standoff 228/230]: record the answer BEFORE the slots are written, so a run
            // that overwrites SWPINFO names the call that did it.
            //
            // N5STA IS THE POINT OF THIS LINE. Standoff 230 established the layout, the message base
            // and the 377B answer are all correct (78 successful 377B answers into SWMSG on the
            // classic lane), so what is left is ORDERING - and N5STA is how ownership of the node is
            // declared. SINTRAN parks its OWN swapper states in this slot (SWPWAIT=5, SWPPING=6,
            // PSWWAIT=7; deep dive line 526), which are NOT ND-500 statuses. Answering into a node
            // showing 5/6/7 means writing over a block SINTRAN currently owns - and the swapper's
            // SWPINFO pointer lives in the parameter-3 value slot we are about to write.
            // Also log SWPINFO itself, so "was there a live request pointer here" is answered
            // rather than reasoned about.
            if (MonAnswerLog.Count < 200)
            {
                ushort staAtAnswer = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N5STA * 2));
                ushort swpiHi = host.ReadNd100Word(msgBase + 0x88u);
                ushort swpiLo = host.ReadNd100Word(msgBase + 0x8Au);
                MonAnswerLog.Add($"MON {monNumber:X4} argc={argCount} msgBase=0x{msgBase:X8}"
                                 + $" N5STA={staAtAnswer}"
                                 + (staAtAnswer >= 5 && staAtAnswer <= 7
                                        ? "(SINTRAN-OWNED swapper state!)" : string.Empty)
                                 + $" SWPINFO=0x{swpiHi:X4}{swpiLo:X4}"
                                 + (argCount >= 3 ? "  <== reaches slot k=2 (msgBase+0x88)" : "")
                                 // THE VALUES WE ARE ABOUT TO WRITE. Section 245 established that
                                 // the write itself is correct on both lanes - the classic lane
                                 // does it 187 times and completes - so the difference has to be
                                 // WHAT is written. Print it rather than reason about it: if
                                 // classic's argValues[2] is non-zero and ours is zero, the defect
                                 // is wherever the octobus path fills argValues, not in this loop.
                                 + BuildArgValueTrace(argCount, argValues)
                                 // AND THE ADDRESSES. Section 247: `argv` shows what we WRITE,
                                 // never where the operands came from, and a value of 0 read from
                                 // a real address is indistinguishable from a placeholder for a
                                 // missing one. That ambiguity cost a whole wrong root cause.
                                 + BuildArgAddrTrace(argCount, argAddresses));
            }
        }

        /// <summary>Writes the address and the value of each argument.</summary>
        /// <param name="msgBase">Byte address of the message.</param>
        /// <param name="argCount">Number of arguments.</param>
        /// <param name="argAddresses">Address of each argument, 0 for an unused one.</param>
        /// <param name="argValues">Value of each argument.</param>
        private void WriteCallArguments(uint msgBase, uint argCount, uint[] argAddresses, uint[] argValues)
        {
            // DIAGNOSTIC EXPERIMENT SWITCH - default OFF, and this is NOT a fix.
            //
            // The value slots are at the RIGHT place: reference
            // ND5000-ND100-MESSAGE-PROCESSING-REFERENCE-2026-08-23.md:2333 and :2100 put 5AP3 at
            // 0o104 and 5DP3 at 0o105, so parameter 3's 32-bit cell IS message bytes 0x88..0x8B -
            // which is also SINTRAN's HSWPI/SWPINFO. That collision is BY DESIGN on SINTRAN's side
            // (the swapper path's NUMPA is 6, naming parameters 2 and 3 as the written-back ones).
            //
            // The classic lane answers MON 377B 187 times, argc=4 every time, lands on that same
            // cell every time, and COMPLETES. So the overwrite is demonstrably harmless there, and
            // suppressing it would be papering over a symptom, not repairing a defect.
            //
            // This switch exists only to answer ONE causality question that no amount of reading
            // can settle: on the octobus lane, does the run get past its two demand-page calls if
            // the parameter-3 value slot is left alone? A yes does NOT license keeping this on - it
            // localises the defect to something that only matters when that cell is disturbed, and
            // the real repair goes wherever that leads. A no removes the cell from the hunt for
            // good. Revert to unset after the measurement either way. [standoff 243]
            bool skipValueSlots = !string.IsNullOrEmpty(
                System.Environment.GetEnvironmentVariable("RETROCORE_ND500_SKIP_MON_VALUE_SLOTS"));

            for (uint k = 0; k < argCount; k++)
            {
                uint addrSlot = msgBase + (0x40u + 4u * k); // HW 0o40+2k = byte 0x40+4k
                uint valSlot = msgBase + (0x80u + 4u * k);  // HW 0o100+2k = byte 0x80+4k
                uint a = argAddresses != null && k < argAddresses.Length ? argAddresses[k] : 0;
                uint v = argValues != null && k < argValues.Length ? argValues[k] : 0;
                host.WriteNd100Word(addrSlot, (ushort)(a >> 16));
                host.WriteNd100Word(addrSlot + 2, (ushort)(a & 0xFFFF));
                // DO NOT WRITE A VALUE WE DO NOT HAVE. Writing a placeholder zero into a
                // parameter slot is not neutral: on the swapper path, parameter 3 IS SINTRAN's
                // HSWPI/SWPINFO ("which process is the swapper serving"), and zeroing it makes
                // LNEWSWAP take the "nobody is being served" arm and abandon the request.
                // Measured, sections 241-245: suppressing this one write flips `place-domain`
                // from STALL to OK. argCount stays at its carved value because SINTRAN reads it
                // as NUMPA; only the VALUE write is withheld. [standoff 246]
                // AN UNUSED SLOT IS NOT A SLOT WHOSE VALUE IS ZERO.
                //
                // Nd500CpuProcessBridge fills `values[k]` with a placeholder 0 whenever the
                // operand ADDRESS is 0 - its own comment says "Address 0 = missing/unused slot:
                // record 0, don't fault on it". That placeholder is for the trace. Writing it
                // into the message converts "this argument does not exist" into "this argument
                // is zero", and destroys whatever SINTRAN staged in the slot.
                //
                // It is not hypothetical: the swapper calls MON 377B with TWO operand addresses
                // and argCount 4, so slots 2 and 3 are unused - and slot 2 is HSWPI/SWPINFO,
                // SINTRAN's record of which process the swapper is serving. Zeroing it makes
                // LNEWSWAP (MP-P2-N500.NPL:933, `IF D><0`) take the "nobody is being served" arm
                // and abandon the request. Measured end to end in standoffs 241-246; suppressing
                // this one write flips `place-domain` from STALL to OK.
                //
                // argCount is deliberately NOT reduced - SINTRAN reads it as NUMPA. Only the
                // VALUE write is withheld, and only for slots that carry no operand address.
                if (skipValueSlots || a == 0)
                    continue;
                host.WriteNd100Word(valSlot, (ushort)(v >> 16));
                host.WriteNd100Word(valSlot + 2, (ushort)(v & 0xFFFF));
            }
        }

        /// <summary>Reads the arguments of a connect call back from the message, for the log.</summary>
        /// <param name="msgBase">Byte address of the message.</param>
        /// <param name="monNumber">Number of the monitor call.</param>
        /// <param name="argCount">Number of arguments.</param>
        private void LogConnectArguments(uint msgBase, ushort monNumber, uint argCount)
        {
            // CONNECT-PATH CONVEYANCE CHECK [2026-09-12]. MON 412B FSCNT's arg[2] is the AccessType
            // (3 = uninitialized) that decides whether the connected output segment's pages get
            // stamped allocate-on-write. SINTRAN reads it from the record's VALUE slot (100B+2k), so
            // read the slots BACK after writing and show exactly what SINTRAN will see - if arg[2]'s
            // value is not 3, conveyance is the bug; if it IS 3, the stamp-skip is elsewhere (the
            // 412B handler's stamp step). Was always on ("FSCNT is rare"); it is not rare in an
            // editor start, so it goes to the Device-level log and is only built when that is on.
            if (monNumber == 0x10A && RetroCore.Common.Logger.IsLogEnabled(RetroCore.Common.Logger.LogLevel.Device))
            {
                var recSb = new System.Text.StringBuilder();
                for (uint k = 0; k < argCount; k++)
                {
                    uint addrSlot = msgBase + (0x40u + 4u * k);
                    uint valSlot = msgBase + (0x80u + 4u * k);
                    uint aBack = ((uint)host.ReadNd100Word(addrSlot) << 16) | host.ReadNd100Word(addrSlot + 2);
                    uint vBack = ((uint)host.ReadNd100Word(valSlot) << 16) | host.ReadNd100Word(valSlot + 2);
                    recSb.Append($" arg[{k}] addr@0x{addrSlot:X}=0x{aBack:X8} val@0x{valSlot:X}=0x{vBack:X8};");
                }
                host.ServicerLog($"[FSCNT-REC]MON 412B record slots SINTRAN reads (arg[2]=AccessType, want 3):{recSb}");
            }
        }

        /// <summary>Copies the text of an output call to SINTRAN's buffer, as the microcode does.</summary>
        /// <param name="msgBase">Byte address of the message.</param>
        /// <param name="monNumber">Number of the monitor call.</param>
        /// <param name="monRole">What the microcode does itself for this call.</param>
        /// <param name="argCount">Number of arguments.</param>
        /// <param name="argAddresses">Address of each argument, 0 for an unused one.</param>
        /// <param name="argValues">Value of each argument.</param>
        private void CopyOutputBuffer(uint msgBase, ushort monNumber, Nd500MonMicrocodeRole monRole, uint argCount, uint[] argAddresses, uint[] argValues)
        {
            // INLINE USER BUFFER for the OUTPUT monitor calls (the microcode's job, hence ours).
            //
            // MP-P2-N500.NPL:140656 tests MIFLAG bit WSMC and takes one of two arms: if the bit is
            // CLEAR it sends 3RMED (MICFU 10B) and we fetch the buffer; if SET it reads the buffer
            // straight out of the message at ABUFA. MEASURED with a whole-run MICFU tally on the
            // ND500 lane - NOT the staged ring, which only holds ~52 messages and cannot answer
            // "did this ever happen":
            //     12B:1 13B:8 14B:44 17B:8 20B:2 21B:2 23B:3 24B:218 25B:142 26B:1 30B:2 31B:3
            // 218 3MONCO and 142 3TRACO prove the counter works; 10B is absent, so SINTRAN NEVER
            // asks. It takes the inline arm, reads ABUFA, and prints whatever happened to be there
            // - which is why CPU-STAT's report came out as structured garbage while its own buffer
            // held the right text. Catalog: the microcode inline-copies for {504B, 511B, 512B}
            // (deep dive 2091/2423, CALL_5XX 004013B -> CALL_5_MATCH 013667B), buffer max 4000B
            // bytes, addressed through ABUFA = 140B.
            //
            // SCOPE, deliberately narrow: only 504B is done here. Its operand layout is MEASURED
            // (arg1 = byte count, arg2's ADDRESS = the buffer):
            //     MON 504B argc=3 | [0] @0xC8=1 | [1] @0xCC=0x13 | [2] @0x1000103A="CPU "
            // 511B and 512B are documented to share the inline path but their operand layouts are
            // NOT verified here, and guessing one would corrupt a message rather than fail. Add
            // them when a run shows their shape.
            // THE MICROCODE'S INLINE-COPY SET IS EXACTLY {504B, 511B, 512B} - CALL_5XX
            // 004013B-004016B -> CALL_5_MATCH 013667B, screened at CALL_END 013613. Those three
            // and no others: for them the microcode copies the user's buffer into the message
            // BEFORE stopping, so the ND-100 never needs a second fetch.
            //
            // 513B IS DELIBERATELY EXCLUDED even though it is the most-used of the group in the
            // programs we are about to run, and even though it shares the ND-100 handler body
            // with 512B (both reach 142053). Sharing a SINTRAN handler is NOT sharing a microcode
            // obligation, and the 5MPM reference says so in as many words: "An emulator that
            // treats 512B and 513B alike will be wrong on the ND-5000 side." Adding it here
            // because the number is adjacent is the adjacency-is-not-dispatch error.
            //
            // 511B (DVIO) shares its routine with 504B outright - MP-P2-N500.NPL:140627 is
            // `SUBR DVIO,NOUTSTR` with BOTH LABELS ON ONE ADDRESS - so the outbound copy, the
            // byte count and the 4000B ceiling are identical. NOTE 141016: DVIO is BIDIRECTIONAL
            // and reads bytes BACK afterwards via the DVINST path. Only the OUTBOUND leg is done
            // here; whether the return leg needs anything from us is UNVERIFIED.
            // Driven off the SAME table that produced the log line above, so the behaviour and the
            // thing we report about the behaviour cannot drift apart. 504B is Measured live;
            // 511B and 512B were Inferred and are now MICROCODE-VERIFIED (2026-08-26) - the copy
            // routine at 010662 is entered by all three and reads the MON number nowhere, so
            // there is no per-MON layout left to guess. Any grade that is still short of that
            // says so on every call in the log.
            bool inlineCopyMon = Nd500MonRoles.RequiresInlineCopy(monRole);
            if (inlineCopyMon && argCount >= 3 && ProcessHost != null
                && argAddresses != null && argAddresses.Length >= 3
                && argValues != null && argValues.Length >= 2)
            {
                // [V] THE LAYOUT AND BOTH GUARDS ARE THE MICROCODE'S OWN, read out of the copy
                // routine at 010662 in CONT-STORE-10611 (2026-08-26). Read, not measured-then-
                // generalised.
                //
                // WHERE THE COUNT AND THE POINTER COME FROM. The routine walks the argument
                // list writing each argument's ADDRESS and VALUE into the message (0o40 bytes
                // apart - that is the 0x40/0x80 slot pair written just above), and keeps two:
                //   010673  AM#20 := DLADDR      % arg[1]: its ADDRESS, and read 4 bytes
                //   010674  AM#34 := DATA        % arg[1]: its VALUE      -> THE BYTE COUNT
                //   010701  AM#20 := DLADDR      % arg[2]: its ADDRESS
                //   010702  AL#34 := AM#20       % arg[2]: its ADDRESS    -> THE SOURCE BUFFER
                // and the copy loop then uses exactly those two and nothing else:
                //   010720  AL#11 := AM#34       % limit  = the count
                //   010725  DP    := AL#34+AM#11 % source = buffer + running index
                // (010706-010713 is the second arg[2] arm; it lands on the same AL#34.)
                // That is argValues[1] and argAddresses[2] - what this code already did for
                // 504B off one live measurement, now confirmed for all three by reading.
                //
                // BOTH GUARDS BELOW ARE THE HARDWARE'S, NOT OURS:
                //   010716  ALU,ADIR A,AM#34 COND,MZRO ... 10723    % count == 0    -> skip copy
                //   010717  ALU,A-B-1 A,SARG B,AM#34 COND,MSGN ... 10735,4000
                //                                                   % count > 0o4000 -> skip copy
                // 0o4000 = 2048 = InlineBufferMaxBytes. That cap was carried here as "the
                // documented com-buffer max"; it is now a word in the control store.
                //
                // MIND THE SENSE OF THE SECOND ONE. An over-size count makes the microcode copy
                // NOTHING - it does not clamp and copy a prefix. Copying a truncated buffer
                // would be the divergence, and it is the "helpful" change someone will reach
                // for. It also stays the right thing for a count that is simply not this
                // layout: a bad inline buffer changes the PROGRAM'S CONTROL FLOW (measured:
                // output stopped after 2 calls instead of 39), not just its text.
                int wanted = (int)argValues[1];
                if (wanted <= 0 || wanted > InlineBufferMaxBytes)
                {
                    if (InlineBufferLog.Count < InlineBufferLogMax)
                    {
                        InlineBufferLog.Add($"MON {Convert.ToString(monNumber, 8)}B DECLINED:"
                            + $" count={wanted} outside 1..{InlineBufferMaxBytes}"
                            + " - the microcode copies nothing in this case either");
                    }
                }
                if (wanted > 0 && wanted <= InlineBufferMaxBytes)
                {
                    byte[] inline = new byte[wanted];
                    bool readOk = ProcessHost.TryReadDataBytes(argAddresses[2], inline, wanted);
                    if (!readOk && InlineBufferLog.Count < InlineBufferLogMax)
                    {
                        InlineBufferLog.Add($"MON {Convert.ToString(monNumber, 8)}B DECLINED:"
                            + $" TryReadDataBytes(0x{argAddresses[2]:X8}, {wanted}) returned false"
                            + $" - host is {ProcessHost.GetType().Name}; SINTRAN will read stale"
                            + " message content and print it");
                    }
                    if (readOk)
                    {
                        // ABUFA HOLDS A POINTER - IT IS NOT THE BUFFER. MP-P2-N500.NPL:140675
                        // reads it and stores what it finds into N100A:
                        //     *AAX ABUFA-N500A; LDDTX; AAX N100A-ABUFA; STDTX  % ND-100 PHYSICAL ADDR
                        // i.e. LDDTX loads FROM the ABUFA slot. MEASURED the wrong way first:
                        // writing the text into the message at 2*140B made the console print exactly
                        // two NUL bytes for a 2-byte call - SINTRAN was reading the real buffer,
                        // which was still zero, and ignoring what we had put in the slot area.
                        // So: read the pointer, resolve it the same way every other ND-100 copy
                        // destination in this file is resolved, and write the text THERE.
                        ushort abufaHi = host.ReadNd100Word(msgBase + (uint)(ABUFA_WORD_OFFSET * 2));
                        ushort abufaLo = host.ReadNd100Word(msgBase + (uint)(ABUFA_WORD_OFFSET * 2) + 2);
                        uint abufaRaw = ((uint)abufaHi << 16) | abufaLo;

                        // ABUFA IS A WORD ADDRESS ON BOTH GENERATIONS - NOT a flat byte address.
                        //
                        // This used ResolvePhysicalCopyAddress, whose ND-5000 arm is
                        // `Nd500AddressBase + addr` because the COPY FAMILY's addrA/addrB really
                        // are flat byte addresses in the 5MPM window. ABUFA does not come from
                        // there. It is the ND-100 buffer pointer SINTRAN stores for itself
                        // (MP-P2-N500.NPL:140675 loads it and keeps it as N100A, an ND-100
                        // PHYSICAL address), and the ND-100 addresses a WORD.
                        //
                        // MEASURED, one run, no inference needed. ABUFA read back as 0x00216800:
                        //     0x216800 << 1        = 0x0042D000
                        //     Nd500AddressBase+it  = 0x00636800
                        // and the ND-100 buffers SINTRAN itself uses in the SAME run are
                        // 0x42CC00, 0x42D000 and 0x42D400, beside message bases 0x428D30 and
                        // 0x428E30. 0x42D000 is one of them exactly; 0x636800 is two megabytes
                        // outside the window. So we were writing the text 2 MB away from where
                        // SINTRAN reads it, and it printed whatever stale bytes were at the real
                        // buffer - the "structured garbage" symptom.
                        //
                        // The classic lane never saw this because ITS arm of the resolver is
                        // already `addr << 1`; only the ND-5000 arm diverges, and only ABUFA is
                        // affected. The block-copy resolver is CORRECT for the copy family and is
                        // deliberately not touched - the same number can be a word address in one
                        // message field and a byte address in another.
                        uint abufaByte = abufaRaw << 1;
                        if (InlineBufferLog.Count < InlineBufferLogMax)
                        {
                            System.Text.StringBuilder ib = new System.Text.StringBuilder();
                            ib.Append($"MON {Convert.ToString(monNumber, 8)}B n={wanted}");
                            ib.Append($" src=0x{argAddresses[2]:X8} ABUFA raw=0x{abufaRaw:X8}");
                            ib.Append($" -> 0x{abufaByte:X8}");
                            ib.Append(abufaByte != 0 ? " COPIED \"" : " NOT COPIED (resolve gave 0) \"");
                            for (int q = 0; q < wanted && q < 24; q++)
                            {
                                byte b = inline[q];
                                ib.Append(b >= 0x20 && b < 0x7F ? (char)b : '.');
                            }
                            ib.Append('"');
                            InlineBufferLog.Add(ib.ToString());
                        }
                        if (abufaByte != 0)
                        {
                            for (int i = 0; i < wanted; i += 2)
                            {
                                // Big-endian pack, matching every other halfword written here. An
                                // odd final byte pairs with 0 rather than reading past the buffer.
                                ushort hw = (ushort)(inline[i] << 8);
                                if (i + 1 < wanted) hw |= inline[i + 1];
                                host.WriteNd100Word(abufaByte + (uint)i, hw);
                            }

                            // NOTHING IS WRITTEN IN FRONT OF THE MESSAGE. This used to set bit 0
                            // of the word at msgBase - 16, taking it for MIFLAG bit WSMC. MIFLAG is
                            // a field of SINTRAN's CPU datafield, reached through B in ND-100
                            // memory (RP-P2-N500.NPL 131533). In the MESSAGE the same displacement,
                            // 177770B, is 500TU: the process's CPU time used, a double word in
                            // 20 ms units. MEASURED 12-OCT-2026 in nd100x under SINTRAN III
                            // VSX/500 L: with the write every process that had printed anything
                            // showed 0x00010000 there and PROCESS-STATUS said "21 min 50.7 s";
                            // without it SINTRAN still takes the inline arm and the cell stays 0.
                        }
                    }
                }
            }
        }

        /// <summary>Counts the call and keeps the last answer for the reports.</summary>
        /// <param name="msgBase">Byte address of the message.</param>
        /// <param name="savedP">Where the process goes on.</param>
        /// <param name="monNumber">Number of the monitor call.</param>
        /// <param name="argCount">Number of arguments.</param>
        /// <param name="argValues">Value of each argument.</param>
        private void CountMonitorCallStop(uint msgBase, uint savedP, ushort monNumber, uint argCount, uint[] argValues)
        {
            // DIAGNOSTIC (2026-07-29): capture WHAT we hand back on a MON stop, because for the
            // SWAPPER's message SINTRAN does not treat this as an ordinary monitor call. On
            // MICFU 3START/3MONCO with STOPR=MOCALL it calls MCHANDLE, and MON 377B (N5SWAP,
            // "MON.CALL USED BY THE SWAPPER", MP-P2-N500.NPL:1273) is dispatched through
            // SWPDECODER, which switches on the message's SWPFU field:
            //     IF A >> SWFMAX GO FAR ESWPFATAL ... A GOSW ESWPFATAL, LNEWSWAP, ...
            // SWACTIVE = 0 and GOSW index 0 IS ESWPFATAL, so answering while SWPFU is still the
            // 0 that SWMESS:438 wrote produces exactly the console's "Fatal error from Swapper /
            // ERROR CODE 201B". Recording MCNO together with the SWPFU we are about to leave in
            // the message is the only way to tell "the swapper never set a function" apart from
            // "we answered a message the swapper had not finished with".
            // Counted here because this IS the post: the stop record is written and SINTRAN
            // is about to be told the process stopped. See MonitorCallStopsPosted.
            MonitorCallStopsPosted++;
            LastAnswerMonNumber = monNumber;

            // TALLY EVERY MON NUMBER, UNCAPPED. MonAnswerLog above stops at 200 entries, which is
            // fine for reading a trail and useless for answering "did this program ever exit?" -
            // a long run blows the cap and the one call that matters may be entry 900.
            //
            // WHY IT IS NEEDED: "did the DOM program run?" was answered for weeks by whether a
            // marker STRING appeared on the console, and the whole eight-program queue was
            // reported clean on that basis while not one program completed. MON 0B is
            // ExitFromProgram - a program that reaches it finished; one that does not, did not.
            // Counted at the STOP, not at the answer, because an exit does not need an answer and
            // counting at the answer site would silently miss the very call this exists to see.
            //
            // Bounded by the number of DISTINCT MON numbers (about 30), not by call volume.
            int monSeen;
            MonCallsByNumber.TryGetValue(monNumber, out monSeen);
            MonCallsByNumber[monNumber] = monSeen + 1;
            LastAnswerSwpfu = host.ReadNd100Word(msgBase + SWPFU_WORD_OFFSET * 2);

            // Tally SWPFU across the whole run, not just the last answer. SWPDECODER
            // (MP-P2-N500.NPL:135451) is a GOSW on this value:
            //   0 ESWPFATAL, 1 LNEWSWAP, 2 LSWPAGE, 3 LPRSUSPEND,
            //   4 LALLOPAGE, 5 LDATREADY, 6 LCLTSB
            // so it says which SINTRAN paths the swapper actually drives.
            //
            // TWO CORRECTIONS, both measured 2026-08-29, both of which had been guiding the hunt:
            //  - arm 0 is ALSO SWACTIVE, written by the ND-100 in 5ACTSWAPPER (145011) on every
            //    handover, so bucket 0 is mostly handovers and not fatals. See SwpfuHistogram().
            //  - arm 4 is NOT the discriminator. The CLASSIC lane reaches "Allocating memory" and
            //    still never asks for 4 (measured: ESWPFATAL:80 LNEWSWAP:112 LSWPAGE:84). The
            //    difference between the lanes is arm 2 (LSWPAGE), which classic drives 84 times
            //    and the octobus lane never drives at all.
            if (LastAnswerSwpfu < SwpfuHistogramSize)
                _swpfuCounts[LastAnswerSwpfu]++;
            LastAnswerSwpStat = host.ReadNd100Word(msgBase + SWPSTAT_WORD_OFFSET * 2);
            LastAnswerSavedP = savedP;
            LastAnswerArgCount = argCount;
            LastAnswerArg0 = argValues != null && argValues.Length > 0 ? argValues[0] : 0;
            LastAnswerArg1 = argValues != null && argValues.Length > 1 ? argValues[1] : 0;
        }
    }
}
