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
    // The messages that start a process or let it go on, one method for each.
    public sealed partial class Nd500MicrocodeServicer
    {
        /// <summary>Starts a process, or lets it go on after a trap.</summary>
        /// <param name="msgBase">Byte address of the message.</param>
        /// <param name="micfu">The kind of message.</param>
        /// <param name="understood">False when the message is refused.</param>
        /// <returns>True when the message is answered now, false when the next stop of the process answers it.</returns>
        private bool StartProcess(uint msgBase, ushort micfu, out bool understood)
        {
            understood = false;
            // M1 answer-at-stop: when a ProcessHost takes the start, the
            // message stays WAITING(2) and the process's next STOP
            // answers it (AnswerProcessStop) - the microcode's
            // answer-in-place model. Without a host: the pre-CPU
            // immediate-answer placeholder.
            // STEP 0 INSTRUMENTATION (D4 SWPINFO gap, 2026-07-20) - pure logging, no
            // behaviour change. The swapper's first work-message pointer is
            // SWMSG.SWPINFO at word offset HSWPI = 0o104 (= 68 dec) within the message
            // [V, L07 SYMBOL-1-LIST; carve CARVE-SWAPPER-CONTEXT-BLOCK-BUILDER-2026-07-20.md
            // section 6: SWMESS 133654 "*AAX HSWPI; STDTX" = MMESSAGE =: SWMSG.SWPINFO].
            // On a workless start SWPINFO is zero; the swapper then RIOM-reads an empty
            // message and null-derefs at 0x0800913B. Logging it here (before the swapper
            // runs) confirms SWPINFO==0 at start-time AND that this fires ALONGSIDE the
            // swapper's later MON 377B self-announce - the two facts needed before landing
            // the idle-on-no-work gate. msgBase is the SWMSG byte address; fields are word*2.
            // DIAGNOSTIC (2026-07-29): count 23B/25B arrivals at the TOP of the case, before
            // any host check. A taken start returns early and never raises MessageProcessed,
            // so the MICFU trace cannot distinguish "3START never arrived" from "3START was
            // taken silently" - and those need completely different fixes.
            StartMessagesSeen++;
            LastStartMicfu = micfu;

            {
                const uint HSWPI = 0x44; // 0o104 = 68 dec, word offset of SWPINFO in SWMSG
                ushort swpiLo = host.ReadNd100Word(msgBase + HSWPI * 2);
                ushort swpiHi = host.ReadNd100Word(msgBase + (HSWPI + 1) * 2);
                // Surface it as state, not just a Device-level log line (which never
                // reaches test output). SWMESS:435 does "MMESSAGE =: SWMSG.SWPINFO", so a
                // ZERO here means SINTRAN started the swapper with NO work attached.
                // BYTE ORDER (corrected 2026-07-29): the ND-100 stores a 32-bit value
                // HIGH WORD FIRST, so the word at HSWPI is the HIGH half and HSWPI+1 the
                // LOW half. Composing them the other way round makes a perfectly good
                // pointer look like garbage: a real SWPINFO of 0x00008E30 (the message at
                // byte 0x00428E30, visible in the MICFU trace) reads back as 0x8E300000,
                // and the "swpiLo == 0 && swpiHi == 0" test below then reports "no work
                // posted" for a message that HAS work. The names swpiLo/swpiHi are kept
                // as the raw word slots they are; the composition is what was wrong.
                LastStartSwpInfo = ((uint)swpiLo << 16) | swpiHi;
                LastStartMsgBase = msgBase;
                host.ServicerLog($"MAILBOX START-SWPINFO @word 0x{msgBase >> 1:X6} micfu={micfu:X2}B: " +
                    $"SWMSG.SWPINFO word[0o104]=0x{swpiLo:X4} word[0o105]=0x{swpiHi:X4} " +
                    $"(SWPINFO=0x{LastStartSwpInfo:X8}) - " +
                    $"{((swpiLo == 0 && swpiHi == 0) ? "ZERO: no work posted, swapper should IDLE not deref" : "NON-ZERO: real work present")}");
            }

            bool startTaken = false;
            if (ProcessHost != null)
            {
                // THE CONTEXT-BLOCK ADDRESS IS COMPUTED FOR BOTH GENERATIONS (2026-08-24).
                //
                // This used to live inside the Samson branch only, so on ND500
                // LastStartContextAddress stayed 0 and anything wanting the block had
                // nowhere to look. That is wrong: the ND500 microcode computes the very
                // same address. CONT-STORE-10611 011527/011542 take the register-block base
                // from control-store cell 007773B (measured larg=00025000) and add a byte
                // offset - which is exactly ContextBlockAreaBase + 0x100 + 0x100*X5CPU.
                //
                // Confirmed against the MICROWORD lane's own dump: base 0x25000 + 0x100
                // gives 0x25100, and phys 0x25100 holds the running process's block
                // (reg0 P = 0x08000004, the full virtual address). 0x25200 is the next
                // process, same shape - so the formula is per-process, not per-program.
                //
                // Hoisted rather than copied: ONE computation, both generations, so the
                // ND500 and Samson paths can never resolve to different blocks.
                ushort startX5Cpu = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.X5CPU * 2));
                LastStartX5Cpu = startX5Cpu;
                // The base itself is not ours to invent either. OctobusND5000Station sets
                // ContextBlockAreaBase on the SAMSON path from the patched control-store
                // cell; on ND500 nobody sets it, so ask the host for the SAME cell the
                // ND500 microcode reads - control-store word 007773B, which SINTRAN
                // patches at CS-load time (measured larg=00025000 = ND-500 page 450000B,
                // the register block MEMORY-CONFIGURATION reports).
                // Not known: 0. The ND500 then starts from the 21B register image, the ND5000
                // has no other source and refuses the message below.
                bool blockKnown = _registerBlocks.TryGetProcessContextAddress(startX5Cpu, out uint startContext);
                LastStartContextAddress = startContext;

                if (Generation == Nd500Generation.ND5000)
                {
                    // R2b - the SAMSON start has no 21B image; NEWCNTXT
                    // loads the per-process context block. Addressing
                    // [V CNTXT-BLOCK-DECODE-2026-07-17.md, GET_CNTXT
                    // B30 @013370]: idx = X5CPU (message HW 4) + 1,
                    // ctx = 0o4000 + 0o400*idx ND-500 physical bytes
                    // (base [V], 256-byte stride [D forced by the
                    // CNTXTSAVE/LOAD address arithmetic]). The
                    // CPU_AVAIL srf gate maps to "a process host is
                    // attached and takes the start" here [D].

                    // Context block address. ND-05.017.01 Appendix A.1:
                    //     Start_Of_Register_Block + 400B + Process_No*400B
                    // with 400B = 256 bytes per block and the FIRST BLOCK ALWAYS DUMMY,
                    // which is what the leading +400B accounts for.
                    //
                    // The base is not ours to invent: SINTRAN patches it into
                    // control-store cell OFFSET (0o20) at CS-load time and the microcode
                    // reads it from there (GET_CNTXT 0o13372 and CNTXTLOAD 0o14746 both
                    // JUMP TO the cell). OctobusND5000Station reads the patched cell at
                    // microprogram start and sets ContextBlockAreaBase.
                    //
                    // Without it there is no process to load. MEMORY-CONFIGURATION on a live
                    // SINTRAN III L reports the register block at ND-500 page 124B = 84,
                    // i.e. 0x2A000. The message is answered as refused (5ERANSWER).
                    if (!blockKnown)
                    {
                        LastStartTaken = false;
                        RetroCore.Common.Logger.Log(
                            $"ND-5000: start of process {startX5Cpu} refused, the start of the register blocks is not known. "
                            + "SINTRAN writes it into word 20B of the control store when it loads it.",
                            RetroCore.Common.Logger.LogLevel.Error);
                        return true;
                    }
                    uint ctx = LastStartContextAddress;

                    // DIAGNOSTIC (2026-07-29): record WHICH context block this start
                    // resolved to and the X5CPU it came from. If OnStartProcessND5000
                    // declines because the block's P is 0, the servicer answers the
                    // placeholder way and SWPFU stays SWACTIVE(0) - which SINTRAN's
                    // SWPDECODER dispatches as index 0 = ESWPFATAL, i.e. the console's
                    // "Fatal error from Swapper / ERROR CODE 201B". Reading the block
                    // address off the running servicer is the only way to tell a genuine
                    // swapper fault from us simply looking at the wrong 256-byte slot.
                    startTaken = ProcessHost.OnStartProcessND5000(msgBase, micfu, ctx);
                    LastStartTaken = startTaken;
                }
                else
                {
                    startTaken = ProcessHost.OnStartProcess(msgBase, micfu);
                }
            }
            if (startTaken)
            {
                // This also remembers the message PER PROCESS, so a fault after the pointer
                // is cleared can still be answered on the message that belongs to the
                // faulting process - SetActiveProcessMessage does the recording for every
                // site that moves a process's current message, not just this one.
                // See _processMessageByX5Cpu and RememberProcessMessage.
                _processes.SetActiveProcessMessage(msgBase, "start-taken");
                LastProcessedMicroFunction = (N5MicroFunction)micfu;
                LastProcessedMessageAddress = msgBase;
#if DEBUG_DETAIL
                host.ServicerLog($"MAILBOX START @word 0x{msgBase >> 1:X6}: process taken by host - message stays WAITING, answer at stop");
#endif
                // Return FALSE = "nothing ANSWERED": on ND500 that keeps
                // finished/level-12 from firing (the real interface stays
                // busy until the process's stop answers via MSG_END); the
                // chain walk in ProcessChain continues past this message
                // regardless, because it follows the LINK it captured
                // before servicing.
                return false;
            }
            if (ProcessHost != null)
            {
                // An ATTACHED host declined and we are about to answer OK anyway - see
                // ActivationsDeclinedByAttachedHost (plan item 9.4).
                _activationsDeclinedByAttachedHost++;
            }
            understood = true;
            return true;
        }

        /// <summary>Lets a process go on after a monitor call.</summary>
        /// <param name="msgBase">Byte address of the message.</param>
        /// <param name="micfu">The kind of message.</param>
        /// <param name="understood">False when the message is refused.</param>
        /// <returns>True when the message is answered now, false when the next stop of the process answers it.</returns>
        private bool ContinueAfterMonitorCall(uint msgBase, ushort micfu, out bool understood)
        {
            understood = false;
            // KEEP THE TRACE ARMED THROUGH THE WRITE PHASE (Ronny 2026-09-12: log during the
            // MON call AND after, when the data is written). The 412B connect's answer is NOT
            // the end of the story - the convert then WRITES the output through the connected
            // segment, which faults and drives the swapper; that write phase is where the grow
            // should happen. So we do NOT disarm here; the big ring spans connect -> writes and
            // the end-of-run [MPMWATCH] dump shows both. (Marker only, once.)
            if (_monWinTraceArmed)
            {
                System.Console.WriteLine("[MONWIN] 412B connect answered - KEEPING MPM trace armed through the file-write phase");
                _monWinTraceArmed = false; // stop re-logging this marker; trace stays enabled at the host
            }
            // M2 restart-after-MON-call [V pseudocode §3.8 restart + the
            // fully decoded write-back loop MSG_CONMC_33/4/5 015734-751]:
            //   FUNCV (32-bit @ HW 0o13-0o14, the MCNO/MSWMC slots re-used)
            //     -> the process's X1/I1 (015721: D,X1);
            //   KFLIP (@ HW 0o11, the STOPR slot re-used) -> K flag
            //     (015727/015731: K,ZRO / K,ONE - error convention);
            //   NUMPA re-used as a WRITE-BACK MASK: per set bit k the
            //     32-bit address @0o40+2k gets the 32-bit value @0o100+2k
            //     written into PROCESS memory (carver R6: bit k => param k).
            // Then NEWCNTXT + EXECUTE: the message is NOT answered - it
            // becomes the process's new answer-in-place target, and
            // MSG_CON10 writes 23B back into MICFU (bookkeeping [V 015715]).
            // DIAGNOSTIC: a restart that is DECLINED still gets answered below as though
            // it succeeded, so from SINTRAN's side "resumed" and "quietly not resumed"
            // look identical - it just sends another one. Counting both sides is the only
            // way to see a process that is being restarted and never runs.
            MonitorCallRestartsSeen++;
            if (ProcessHost != null)
            {
                ReadRestartRecord(msgBase, out uint funcv, out bool kFlag, out uint[] wbAddrs, out uint[] wbVals);

                if (ProcessHost.OnMonitorCallRestart(msgBase, funcv, kFlag, wbAddrs, wbVals))
                {
                    MonitorCallRestartsTaken++;
                    TakeRestartTail(msgBase, micfu);
#if DEBUG_DETAIL
                    host.ServicerLog($"MAILBOX 3MONCO @word 0x{msgBase >> 1:X6}: restart taken - FUNCV=0x{funcv:X8} K={(kFlag ? 1 : 0)} " +
                        $"({wbAddrs.Length} write-back pair(s)); message stays WAITING, answer at next stop");
#endif
                    // Same "nothing ANSWERED" shape as the taken start.
                    return false;
                }
            }
            if (ProcessHost != null)
            {
                // An ATTACHED host declined - see ActivationsDeclinedByAttachedHost (9.4).
                _activationsDeclinedByAttachedHost++;
            }
            understood = true; // pre-CPU placeholder: immediate answer
            return true;
        }

        /// <summary>Lets a process go on after a monitor call that gives it data.</summary>
        /// <param name="msgBase">Byte address of the message.</param>
        /// <param name="micfu">The kind of message.</param>
        /// <param name="understood">False when the message is refused.</param>
        /// <returns>True when the message is answered now, false when the next stop of the process answers it.</returns>
        private bool ContinueWithAnswerData(uint msgBase, ushort micfu, out bool understood)
        {
            understood = false;
            // The 3MONCO restart PLUS a bounded block copy of answer data
            // into process memory before EXECUTE [V bus-session decode of
            // 015752-016004, R2-VALIDATION-FROM-BUS-SESSION-2026-07-17.md
            // item 5 - closes architecture doc open question 8]:
            //   source = the ND-100 WORD address at HW 0o140 (ABUFA,
            //            32-bit hi-first, <<1 to bytes - the microcode
            //            reaches +0xC0 via two chained +0x60 MARG hops);
            //   dest   = 26ADD, 32-bit process address at HW 0o15-0o16;
            //   count  = 26NRB bytes at HW 0o17;
            //   GUARD [V]: count >= 0x2000 does NOT reject the message -
            //   it SKIPS the copy and still resumes the process with
            //   K=1 and X1=0o174 (not an error answer).
            // Flow order [V]: NEWCNTXT -> shared 24B fetch (FUNCV/KFLIP/
            // write-back) -> copy -> MICFU:=23B -> EXECUTE.
            if (ProcessHost != null)
            {
                ReadRestartRecord(msgBase, out uint funcv, out bool kFlag, out uint[] wbAddrs, out uint[] wbVals);

                ushort nrb = host.ReadNd100Word(msgBase + 0x1E);  // 26NRB @ HW 0o17
                uint copyDest = ((uint)host.ReadNd100Word(msgBase + 0x1A) << 16)
                              | host.ReadNd100Word(msgBase + 0x1C); // 26ADD @ HW 0o15-0o16
                byte[] copyData = null;
                if (nrb >= 0x2000)
                {
                    // Oversize guard [V]: no copy, forced error result.
                    funcv = 0x7C; // 0o174
                    kFlag = true;
                }
                else if (nrb > 0)
                {
                    uint srcWordAddr = ((uint)host.ReadNd100Word(msgBase + 0xC0) << 16)
                                     | host.ReadNd100Word(msgBase + 0xC2); // ABUFA @ HW 0o140
                    uint srcByte = srcWordAddr << 1;
                    copyData = new byte[nrb]; // rare path - one alloc per 3WMONCO
                    for (uint i = 0; i < nrb; i++)
                    {
                        ushort w = host.ReadNd100Word(srcByte + (i & ~1u));
                        copyData[i] = (i & 1) == 0 ? (byte)(w >> 8) : (byte)w;
                    }
                }

                // THE 26B MESSAGE IS THE CURRENT MESSAGE WHILE IT IS TAKEN. MSG_CONWR runs
                // NEWCNTXT and ADR_MESS (015703-015705) before the copy, so a trap the copy
                // raises is written on THIS message - see AnswerTrapStopLocked. And a take
                // that trapped never reaches MSG_CON10, so MICFU keeps its 26B: that is what
                // tells SINTRAN's SWPDECODER (MP-P2-N500.NPL, near 135641) to page in and
                // send the same 26B again.
                _takeMessageInProgress = msgBase;
                _takeTrapped = false;
                bool taken;
                bool trappedInTake;
                try
                {
                    taken = ProcessHost.OnWaitMonitorCallRestart(msgBase, funcv, kFlag, wbAddrs, wbVals, copyDest, copyData);
                }
                finally
                {
                    trappedInTake = _takeTrapped;
                    _takeMessageInProgress = 0;
                    _takeTrapped = false;
                }
                if (trappedInTake)
                {
                    // Already answered, as a trap stop, by AnswerTrapStop. Nothing more.
                    WaitMonitorCallTakesTrapped++;
                    return false;
                }
                if (taken)
                {
                    TakeRestartTail(msgBase, micfu);
#if DEBUG_DETAIL
                    host.ServicerLog($"MAILBOX 3WMONCO @word 0x{msgBase >> 1:X6}: restart taken - FUNCV=0x{funcv:X8} K={(kFlag ? 1 : 0)} " +
                        $"copy {(copyData != null ? copyData.Length : 0)} byte(s) -> 0x{copyDest:X8}; message stays WAITING");
#endif
                    return false;
                }
            }
            if (ProcessHost != null)
            {
                // An ATTACHED host declined - see ActivationsDeclinedByAttachedHost (9.4).
                _activationsDeclinedByAttachedHost++;
            }
            understood = true; // pre-CPU placeholder: immediate answer
            return true;
        }
    }
}
