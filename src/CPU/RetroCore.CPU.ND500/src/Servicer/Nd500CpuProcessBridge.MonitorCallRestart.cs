//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;

namespace RetroCore.CPU.ND500.Servicer
{
    // Goes on after a monitor call: the answer is written back to the process.
    public sealed partial class Nd500CpuProcessBridge
    {
        /// <summary>
        /// M2: 3MONCO restart-after-MON-call - apply the ND-100's answer to the
        /// parked process and resume it (the microcode's MSG_CONMC -> NEWCNTXT
        /// -> EXECUTE): write-back pairs into process memory, FUNCV -> I1 (the
        /// microcode's X1 naming - same physical register, see Registers.I1),
        /// KFLIP -> the K flag, then un-park (clear WAIT) and ring the doorbell.
        /// The process resumes at the instruction after the CALLG - the parked
        /// PC is already there (the CALLG completed before parking).
        /// </summary>
        public bool OnMonitorCallRestart(uint msgByteAddress, uint funcv, bool kFlag,
            uint[] writeBackAddresses, uint[] writeBackValues)
        {
            if (DeferIfCpuBusyWithAnotherProcess(msgByteAddress))
                return true;
            if (TryResumePreempted(msgByteAddress))
                return true;

            // (There is no swapper special-case here any more: the swapper is REAL executable code
            // that the CPU actually runs, so a 3MONCO on its message is an ordinary restart of a
            // WAIT-parked process and goes down the normal path below. The old intercept existed
            // only to keep a FAKED, codeless swapper "parked but alive".)

            // Only a WAIT-parked process can be restarted; a crashed/halted CPU
            // must not silently "resume" - decline so the servicer answers the
            // placeholder way and SINTRAN sees a normal (if inert) answer.
            if ((cpu.StopMode & StopMode.WAIT) == 0)
                return false;

            // 011473B: bring the NAMED process's context in before resuming it.
            if (!SwitchToProcessIfNeeded(servicer.Messages.ReadMessageX5Cpu(msgByteAddress)))
                return false;

            ApplyRestartWriteBack(writeBackAddresses, writeBackValues);

            // K and FUNCV are the OTHER half of SINTRAN's answer, and for some swapper calls they
            // are the WHOLE of it. The 7-argument MON 377B at swapper $1000023534 is followed
            // immediately by "ifkret" (swapper-k01-pseg.asm:3326) - it tests K and returns on
            // error - so a call whose write-back is empty is not necessarily unanswered; K may be
            // carrying the result. Log it, or the write-back line alone reads as silence.
            {
                // Log the swapper cells AFTER SINTRAN's answer as well as before the call. The
                // before/after pair on a SINGLE call is what separates the two live readings of
                // the 48 MON 377B failures (plan doc, 2026-08-25):
                //   * CASCADE     - the cell is clean going in and dirty coming out, because
                //                   ifkret wrote W1 into it on the K=1 unwind. The NEXT call then
                //                   carries the dirt.
                //   * COMMON CAUSE - the cell is unchanged across the answer and the rejection is
                //                   decided by SWPFU alone, making the dirt a side effect that
                //                   causes nothing.
                // These imply opposite fixes, so do not collapse the pair into one reading.
                var sb = new System.Text.StringBuilder(
                    $"  RESTART K={(kFlag ? 1 : 0)} FUNCV=0x{funcv:X8}");
                if (msgByteAddress != 0)
                {
                    sb.Append($" SWPFU=0x{servicer.Messages.ReadMessageSwpfu(msgByteAddress):X4}"
                        + $" SWPST=0x{servicer.Messages.ReadMessageSwpst(msgByteAddress):X4}");

                    // THE RAW RESTART-RECORD HALFWORDS, OFF THE WIRE.
                    //
                    // K and FUNCV above are DERIVED - ReadRestartRecord turns KFLIP into a bool
                    // (kFlag = kflip != 0) and packs FUNCV from two halfwords. So "K=0" answers
                    // "what did we deliver", never "what did the message carry", and those are
                    // different questions the moment anyone suspects the decode.
                    //
                    // MEASURED 2026-08-26: CAT-CAT5-B06's FIRST MON 422B GSWSP came back K=0,
                    // FUNCV=0 with a write-back of 0 into RetLogSegmentNo - SUCCESS, selecting
                    // segment ZERO, which the manual (ND-860228.2 EN) says cannot happen: the
                    // out parameter "returns the logical segment number actually selected".
                    // That matches neither SINTRAN's documented K=1/1013B for an unserviced
                    // call nor our own C# handler. Ruling the DECODE in or out needed the raw
                    // cells, and reasoning from "the offsets look right in the source" is not
                    // the same evidence as reading them.
                    //
                    // Slots per the MSG_CONMC carve (015676-751): KFLIP @ 0o11 (the STOPR slot
                    // re-used - SIX unions live in this block, so the arm depends on the message
                    // KIND), the write-back MASK @ 0o12 (NUMPA re-used), FUNCV 32-bit across
                    // 0o13/0o14 (MCNO/MSWMC re-used).
                    sb.Append($" | RAW kflip@0o11=0x{servicer.Messages.ReadMessageStopr(msgByteAddress):X4}"
                        + $" mask@0o12=0x{servicer.Messages.ReadMessageNumpa(msgByteAddress):X4}"
                        + $" funcvHi@0o13=0x{servicer.Messages.ReadMessageMcno(msgByteAddress):X4}");

                    // THE MESSAGE BASE ITSELF, so the slot addresses can be WATCHED rather than
                    // derived.
                    //
                    // Why this line exists (2026-09-06): B12 needs the writer of FUNCV=0x6B
                    // (SINTRAN error 153B, "illegal address reference in monitor call"). The
                    // instrument for that already exists - CpuND100.DiagMemWatchAddr is a physical
                    // write watch that records guest PC + PIL per hit - but arming it needs the
                    // PHYSICAL address of the FUNCV slot, and every attempt to compute one from
                    // ADRZERO plus a word/byte convention is a derivation that can be quietly
                    // wrong in a way the log cannot show. Printing the base the servicer is
                    // ALREADY using turns that derivation into a measurement.
                    //
                    // Slots are 16-bit words from this base: kflip 0o11, mask 0o12, FUNCV across
                    // 0o13/0o14 (per the MSG_CONMC carve cited above). FUNCV=0x0000006B with
                    // funcvHi@0o13=0x0000 means the 0x6B sits in the LOW half, at word 0o14.
                    sb.Append($" | msgByteAddress=0x{msgByteAddress:X8}");
                }
                AppendSwapperFnCells(sb, msgByteAddress);
                NoteMonCall(sb.ToString());
                ArmMonLogFreeze(funcv, kFlag);
            }

            cpu.regs.I1 = funcv;   // FUNCV -> X1/I1 [V 015721 D,X1]
            cpu.regs.ST.K = kFlag; // KFLIP -> K [V 015727/015731]

            // The process becomes active: a trap already pending and enabled in its status is
            // taken before its next instruction. See CpuND500.TakePendingTrapAtActivation.
            cpu.ArmActivationTrapCheck();
            NoteExecuting();
            cpu.SetStopMode(cpu.StopMode & ~StopMode.WAIT); // un-park
            if (cpu.RunThreadActive)
                cpu.WakeRunThread();

            MonitorCallRestarts++; // a real SINTRAN answer came back over the bus - see MonPathReport
            return true;
        }

        /// <summary>
        /// Operand addresses captured at MON-call time, with the physical addresses they
        /// translated to in the CALLING process's mapping. Parallel arrays, index-matched,
        /// <c>_writeBackCount</c> entries in use. See the note in OnMonitorCall for why
        /// the translation has to happen there rather than at restart.
        ///
        /// ONE TABLE PER PROCESS (2026-09-19). These were single arrays, overwritten by whichever
        /// process called MON last. MEASURED with two users each in LED-NEW: both programs pass
        /// the SAME logical operand addresses (0x080012A8 for the 503B byte count), so the second
        /// LED's call replaced the first LED's entries, and SINTRAN's answer for the first LED -
        /// count := 5 - was stored into the SECOND LED's physical page. The first LED read its
        /// stale 0x20202020 as the count and ran a parity-strip loop over memory until it
        /// page-faulted. Slot index = X5CPU + 1, so "no process known" (-1) has slot 0.
        /// </summary>
        private uint[][] _writeBackLogicalByProcess = new uint[8][];
        private uint[][] _writeBackPhysicalByProcess = new uint[8][];
        private int[] _writeBackCountByProcess = new int[8];

        /// <summary>The capture slot of the loaded process, growing the tables when needed.</summary>
        private int WriteBackSlot()
        {
            int slot = _loadedX5Cpu + 1;
            if (slot < 0) slot = 0;
            if (slot >= _writeBackCountByProcess.Length)
            {
                int size = _writeBackCountByProcess.Length;
                while (size <= slot) size *= 2;
                System.Array.Resize(ref _writeBackLogicalByProcess, size);
                System.Array.Resize(ref _writeBackPhysicalByProcess, size);
                System.Array.Resize(ref _writeBackCountByProcess, size);
            }
            return slot;
        }

        /// <summary>
        /// How many more descriptor-table dumps the restart log may print (rung 12, 2026-09-09).
        /// The `run` step repeats FN := 0xA on every page-in, so the dump is capped.
        /// </summary>
        private int _descriptorDumpsLeft = 12;

        /// <summary>
        /// The pending stop's MON number and, for 503B (NINSTR/DVINST, device input string),
        /// the logical address of its destination array (argument 4): the restart write-back
        /// dumps that buffer through the process's own mapping, physical address included, so
        /// "SINTRAN said 1 byte read" can be checked against what the program will read.
        /// ND5000UC corpus705 (2026-09-09): NC-A06 posts 503B seven times, each answered with
        /// count 1 (arg 3 := 1), and the buffer word stayed 0x3A000000 - it never saw a CR and
        /// parked; where the byte went is the question this dump answers.
        /// </summary>
        private ushort _lastMonNumber;
        private uint _lastDvinstBufferLogical;
        private int _dvinstDumpsLeft = 12;

        // FIRST-SIGHTING FLAGS for the per-MON microcode-role tag stamped on the trail above.
        // Fixed size, allocated once, no dictionary on a path that runs on every monitor call.
        private readonly bool[] _ucodeRoleSeen = new bool[Nd500MonRoles.MonNumberSpan];

        /// <summary>
        /// The physical address this logical operand resolved to when the process handed it
        /// over, or false when it was never captured (or could not be translated then).
        /// </summary>
        private bool TryGetCapturedWriteBackTarget(uint logicalAddress, out uint physicalAddress)
        {
            // The loaded process's own slot first. Slot 0 second: the swapper's very first MON
            // call is made before the bridge knows which process is loaded (_loadedX5Cpu = -1)
            // and is answered after the switch to process 0.
            int own = WriteBackSlot();
            for (int pass = 0; pass < 2; pass++)
            {
                int slot = pass == 0 ? own : 0;
                if (pass == 1 && own == 0)
                    break;
                uint[] logical = _writeBackLogicalByProcess[slot];
                uint[] physical = _writeBackPhysicalByProcess[slot];
                int count = _writeBackCountByProcess[slot];
                for (int i = 0; logical != null && i < count; i++)
                {
                    if (logical[i] == logicalAddress)
                    {
                        physicalAddress = physical[i];
                        return true;
                    }
                }
                if (pass == 0 && logical != null)
                    break; // this process has its own capture; never borrow another's
            }
            physicalAddress = 0;
            return false;
        }

        private void ApplyRestartWriteBack(uint[] writeBackAddresses, uint[] writeBackValues)
        {
            {
                if (writeBackAddresses == null || writeBackValues == null)
                {
                    NoteMonCall("  RESTART write-back: NONE (addresses or values null)");
                }
                else
                {
                    var sb = new System.Text.StringBuilder("  RESTART write-back:");
                    int m = writeBackAddresses.Length < writeBackValues.Length
                        ? writeBackAddresses.Length : writeBackValues.Length;
                    for (int k = 0; k < m; k++)
                        sb.Append($" @0x{writeBackAddresses[k]:X8}:=0x{writeBackValues[k]:X8}");
                    if (m == 0) sb.Append(" (empty)");
                    // RUNG 2 (2026-09-08): the swapper's fn-30B worker (1000006134) rejects with
                    // 2067B when the message's segment id (halfword at R+0o20) is below 7 or above
                    // the bound `h wconv $1000224124` = octal offset 0o224124 = 0x12854 -> the
                    // HALFWORD at 0x08012854 (the same cell AppendTableAState prints as ID-BOUND).
                    // run642/643 stamped 0x08022124 here - a wrong conversion that read 0 on both
                    // rounds. Stamp the real cell on every restart line, through the process mapping.
                    if (cpu.TryTranslateDataForInspection(0x08012854u, out uint boundPa))
                        sb.Append($" | id-bound.hw[0x08012854]=0x{(cpu.ReadPhysicalWord32ForInspection(boundPa) >> 16) & 0xFFFF:X4}@pa0x{boundPa:X6}");
                    else
                        sb.Append(" | id-bound.hw[0x08012854]=(untranslatable)");
                    NoteMonCall(sb.ToString());
                    // RUNG 12 (2026-09-09): descriptors 10..12 as the swapper will see them when it
                    // picks up THIS job (FN := fn) - the check that answers 2067B reads
                    // descriptor[id].+0o14 and byte +5, and only the macro passes it for segment
                    // 0xB although both rounds ran the same declare sequence. Read through the
                    // process mapping (the table lies beyond the DSEG image, lesson #48). The
                    // microword harness prints the same rows at its MSG_CONMC write-back.
                    if (_descriptorDumpsLeft > 0)
                    {
                        for (int k = 0; k < m; k++)
                        {
                            if (writeBackAddresses[k] != 0x080240B0u)
                                continue;
                            uint fn = writeBackValues[k];
                            if (fn != 0x18 && fn != 0x0A && fn != 0x00 && fn != 0x09)
                                continue;
                            _descriptorDumpsLeft--;
                            ushort? ReadHalfword(uint logical)
                            {
                                if (!cpu.TryTranslateDataForInspection(logical, out uint pa))
                                    return null;
                                uint word = cpu.ReadPhysicalWord32ForInspection(pa & ~3u);
                                return (ushort)((pa & 2) == 0 ? word >> 16 : word & 0xFFFF);
                            }
                            NoteMonCall($"  DESCRIPTORS at FN:=0x{fn:X2} (macro, through CpuND500 translation):\n"
                                + SwapperDescriptorDump.Format(ReadHalfword, 10, 3, "    "));
                            break;
                        }
                    }
                }
            }
            if (writeBackAddresses == null || writeBackValues == null)
                return;

            int n = writeBackAddresses.Length < writeBackValues.Length
                ? writeBackAddresses.Length : writeBackValues.Length;
            for (int k = 0; k < n; k++)
            {
                if (writeBackAddresses[k] == 0)
                    continue;
                // Prefer the address resolved while the CALLER was mapped; fall back to the
                // virtual path only when this operand was never captured.
                // CAPTURED vs CURRENT. Section 252 measured the write-back running, writing the
                // right value (0x00008E30 into 0x080240B4), and the ND-500 program reading ZERO
                // from that address on its very next call - so the store lands somewhere the
                // program does not read. The suspect is this preference for a physical address
                // captured at CALL time: the first MON 377B is made with X5CPU=-1 (no process
                // loaded) and the context switch to process 0 happens afterwards, immediately
                // before this write-back. Print both addresses so "stale capture" stops being a
                // theory. Do NOT drop the capture on the strength of this - it exists because of
                // a real fault, documented above _writeBackLogical.
                bool haveCaptured = TryGetCapturedWriteBackTarget(writeBackAddresses[k], out uint physical);
                bool haveCurrent = cpu.TryTranslateDataForInspection(writeBackAddresses[k], out uint currentPhysical);
                if (MonCallLog.Count < 512)
                {
                    string capturedVsCurrent =
                        $"    WB[{k}] @0x{writeBackAddresses[k]:X8}:=0x{writeBackValues[k]:X8}"
                        + (haveCaptured ? $" captured=0x{physical:X8}" : " captured=NONE")
                        + (haveCurrent ? $" current=0x{currentPhysical:X8}" : " current=UNTRANSLATABLE")
                        + (haveCaptured && haveCurrent && physical != currentPhysical
                               ? "  <== MISMATCH, the store goes to the captured one" : string.Empty);
                    MonCallLog.Add(capturedVsCurrent);
                }
                if (haveCaptured)
                    cpu.WritePhysicalWord32ForInspection(physical, writeBackValues[k]);
                else
                    cpu.WriteVirtualMemory32(writeBackAddresses[k], writeBackValues[k]);

                // TARGETED, UNCAPPED PROBE for the MON 16B (GetTerminalType, monNumber 0x0E)
                // write-back [2026-09-09, LED terminal-type divergence]. The 500 lane proved LED
                // asks its terminal-type question iff it reads the returned type as 0 with K clear;
                // our LED skips it, so the 0 we write is not visible to LED's read. This bypasses
                // the 512-cap MonCallLog (which fills during boot before MON 16B) and reports
                // captured vs current translation and the value read straight back by BOTH paths -
                // the exact "do the two paths reach the same storage" question of section 252/253.
                if (writeBackAddresses[k] == 0x08001534u)
                {
                    string capStr = haveCaptured ? $"0x{physical:X8}" : "NONE";
                    string curStr = haveCurrent ? $"0x{currentPhysical:X8}" : "UNTRANSLATABLE";
                    string physRead = haveCaptured
                        ? $"0x{cpu.ReadPhysicalWord32ForInspection(physical):X8}" : "n/a";
                    string curRead = haveCurrent
                        ? $"0x{cpu.ReadPhysicalWord32ForInspection(currentPhysical):X8}" : "n/a";
                    string virtRead = $"0x{cpu.ReadVirtualMemory32(writeBackAddresses[k]):X8}";
                    NoteMonCall($"  MON16B-WB @0x{writeBackAddresses[k]:X8}:=0x{writeBackValues[k]:X8}"
                        + $" captured={capStr} current={curStr} | readback phys={physRead}"
                        + $" curPhys={curRead} virt={virtRead}"
                        + (haveCaptured && haveCurrent && physical != currentPhysical
                               ? "  <== captured != current: the 0 went to the stale CALL-time physical, LED reads current" : string.Empty));
                }

                // READ-BACK BY BOTH PATHS, IMMEDIATELY. Section 253: value, logical address,
                // physical address and the write itself are all measured correct, and the program
                // still reads zero next call. The write goes out PHYSICAL and the call-time read
                // comes back VIRTUAL; agreeing on a translation number does not prove the two
                // reach the same storage. Reading it straight back by both paths separates three
                // outcomes that are indistinguishable from outside: the write never landed, the
                // paths address different storage, or something clears the cell afterwards.
                if (MonCallLog.Count < 512)
                {
                    string phys = haveCaptured
                        ? $"0x{cpu.ReadPhysicalWord32ForInspection(physical):X8}"
                        : "n/a";
                    string virt = $"0x{cpu.ReadVirtualMemory32(writeBackAddresses[k]):X8}";
                    MonCallLog.Add(
                        $"    WB[{k}] READBACK physical={phys} virtual={virt}"
                        + (phys != virt && haveCaptured
                               ? "  <== THE TWO PATHS DISAGREE" : string.Empty));
                }
            }
            // 503B DVINST: the destination array after the answer, by the process's own mapping
            // (see _lastDvinstBufferLogical). Two words at the buffer and its physical address.
            if (_lastMonNumber == 0x143 && _lastDvinstBufferLogical != 0 && _dvinstDumpsLeft > 0)
            {
                _dvinstDumpsLeft--;
                uint buf = _lastDvinstBufferLogical;
                if (cpu.TryTranslateDataForInspection(buf, out uint bufPa))
                {
                    uint w0 = cpu.ReadPhysicalWord32ForInspection(bufPa & ~3u);
                    uint w1 = cpu.ReadPhysicalWord32ForInspection((bufPa & ~3u) + 4);
                    NoteMonCall($"  DVINST buffer after the answer: logical=0x{buf:X8} phys=0x{bufPa:X8}"
                        + $" words[{bufPa & ~3u:X8}]=0x{w0:X8} 0x{w1:X8} (byte at the pointer = 0x{(w0 >> (int)(8 * (3 - (bufPa & 3)))) & 0xFF:X2})");
                }
                else
                {
                    NoteMonCall($"  DVINST buffer after the answer: logical=0x{buf:X8} UNTRANSLATABLE by the process mapping");
                }
            }
        }

        /// <summary>
        /// 26B 3WMONCO: the 24B restart plus the decoded block copy.
        /// ORDER MATTERS (bus review flag R2-7, fixed 2026-07-17): the microcode
        /// runs MSG_CONMC_0 (write-back) at 015706 and THEN the copy at 015707 -
        /// on a write-back/copy overlap the COPY value survives on hardware.
        /// Delegating to OnMonitorCallRestart AFTER the copy inverted that
        /// (write-back won), so the sequence is inlined here in microcode
        /// order: write-back -> FUNCV/KFLIP -> copy -> un-park.
        /// </summary>
        public bool OnWaitMonitorCallRestart(uint msgByteAddress, uint funcv, bool kFlag,
            uint[] writeBackAddresses, uint[] writeBackValues,
            uint copyDestAddress, byte[] copyData)
        {
            if (DeferIfCpuBusyWithAnotherProcess(msgByteAddress))
                return true;
            if (TryResumePreempted(msgByteAddress))
                return true;

            // Same parked-only rule as the plain restart.
            if ((cpu.StopMode & StopMode.WAIT) == 0)
                return false;

            // 011473B: bring the NAMED process's context in before touching anything - the same
            // prologue the 24B restart runs (the flow order above starts with NEWCNTXT).
            //
            // MEASURED 2026-09-19, two users each running LED-NEW: SINTRAN sent the 26B wake for
            // process 1 (the first LED, waiting for a key) while process 2 (the second LED) was
            // loaded. Without the switch the write-back, FUNCV/K and the input copy all landed in
            // process 2, process 2 was resumed from its page-fault park, and process 1 never ran
            // again - the first user's LED hung for good.
            if (!SwitchToProcessIfNeeded(servicer.Messages.ReadMessageX5Cpu(msgByteAddress)))
                return false;

            // 1. Write-back FIRST [V MSG_CONMC_0 @015706]
            ApplyRestartWriteBack(writeBackAddresses, writeBackValues);
            cpu.regs.I1 = funcv;   // FUNCV -> X1/I1 [V 015721 D,X1]
            cpu.regs.ST.K = kFlag; // KFLIP -> K [V 015727/015731]

            // 2. Copy SECOND [V MSG_CONWR_1 @015707+] - copy wins on overlap
            NoteMonCall($"  26B RESTART X5CPU={_loadedX5Cpu} K={(kFlag ? 1 : 0)} FUNCV=0x{funcv:X8} "
                + $"copy {(copyData != null ? copyData.Length : 0)} byte(s) -> 0x{copyDestAddress:X8}"
                + $" P=0x{cpu.regs.PC:X8} B=0x{cpu.regs.B:X8}");
            if (copyData != null && copyDestAddress != 0)
            {
                // THE COPY WRITES THROUGH THE PROCESS MMU AND STOPS AT THE FIRST FAULT.
                // MSG_CONWR_1 (015752-016004) is a microcode WRITE loop: a missing page traps
                // there like any data write, the trap stop goes on the 26B message (the current
                // message since ADR_MESS - the servicer routes it, see TakeMessageInProgress) and
                // the process stays parked. EXECUTE is never reached, and neither is MSG_CON10
                // (015715/015716, the MICFU := 23B write), so SINTRAN's SWPDECODER sees a 46B on a
                // 3WMONCO message, pages in, puts 26NRB/26ADD back and sends the same 26B again.
                //
                // The old loop ignored WriteVirtualMemory's result and wrote on, so every byte on
                // the missing page was lost and the process resumed reading zeros. MEASURED in
                // nd100x/nd500x on 2026-11-03 (Backup Manager B02): the same copy, done this way,
                // faulted at 0x0805F39C, was resent after the swapper's page-in and wrote all 42
                // bytes.
                //
                // The copy is a new microcode stream after the MON stop, not the tail of the
                // CALLG, so a stale abort flag from that instruction must not swallow its fault
                // (TriggerPageFault records but does not raise while InstructionAborted is set).
                cpu.ClearInstructionAborted();
                _answerCopyInProgress = true;
                _answerCopyTrapped = false;
                int written = 0;
                try
                {
                    for (; written < copyData.Length; written++)
                    {
                        if (!cpu.WriteVirtualMemory(copyDestAddress + (uint)written, copyData[written]))
                            break;
                    }
                }
                finally
                {
                    _answerCopyInProgress = false;
                }

                if (written < copyData.Length)
                {
                    bool trapped = _answerCopyTrapped;
                    _answerCopyTrapped = false;
                    NoteMonCall($"  26B ANSWER COPY STOPPED at byte {written} of {copyData.Length} "
                        + $"(0x{copyDestAddress + (uint)written:X8}): "
                        + (trapped ? "trap stop posted, process stays parked until SINTRAN resends"
                                   : "NO TRAP WAS POSTED - the write failed without raising one"));
                    if (!trapped)
                    {
                        // A failed write that raised nothing has no path back to SINTRAN. Fail
                        // loudly: the process stays parked, nothing is resumed, and the servicer
                        // is told the restart was not taken. Reported in MonCallLog above (the
                        // bridge's channel that the harnesses print) and counted here.
                        AnswerCopyFailuresWithoutTrap++;
                    }
                    return false;
                }
            }

            // 3. Resume (EXECUTE)
            // The process becomes active: a trap already pending and enabled in its status is
            // taken before its next instruction. See CpuND500.TakePendingTrapAtActivation.
            cpu.ArmActivationTrapCheck();
            NoteExecuting();
            cpu.SetStopMode(cpu.StopMode & ~StopMode.WAIT);
            if (cpu.RunThreadActive)
                cpu.WakeRunThread();

            WaitMonitorCallRestarts++; // real SINTRAN answered the wait-variant - see MonPathReport
            return true;
        }
    }
}
