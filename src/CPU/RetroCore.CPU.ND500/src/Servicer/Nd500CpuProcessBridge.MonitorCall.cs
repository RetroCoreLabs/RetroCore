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
    // A monitor call in the process: its parameters are read and the servicer gets the stop.
    public sealed partial class Nd500CpuProcessBridge
    {
        public bool OnMonitorCall(ushort monNumber, uint argCount, uint[] argAddresses, uint returnAddress)
        {
            servicer.WriteCurrentProcess(-1);   // off the CPU before SINTRAN is told

            // CAN THIS STOP BE ANSWERED ON ANY MESSAGE? Ask the servicer, do not re-derive it.
            //
            // THIS GUARD USED TO TEST ActiveProcessMessageAddress ALONE, and that was wrong:
            // the field is CLEARED BY EVERY ANSWER, so a running process legitimately has it at
            // zero. The guard therefore declined calls that AnswerMonitorCallStop - three lines
            // further down - would have resolved from the per-process map without difficulty.
            // CpuND500.IndirectSegments.cs then HALTS the CPU on a false return.
            //
            // WHAT IT COST, measured on the ND-5000 lane 2026-08-27: six halts in one corpus
            // run, on MON 2 (OutByte), MON 26 (32B) and MON 75 (113B) - so programs halted the
            // moment they tried to PRINT. CODE-COVERAGE producing "no output" was exactly this:
            // parked on MON 1B, released by a CR, resumed, and its first act - MON 2 to print
            // its welcome - was declined at this line. The reason string names the MON in
            // DECIMAL while the traces print octal, which cost that session time too: MON 26 is
            // 32B and MON 75 is 113B, not separate calls.
            //
            // The per-process map already exists for precisely this and is already used by the
            // trap answer; SetActiveProcessMessage's own comment names "selecting by the
            // faulting process rather than by whoever moved this last" as THE fix. This applies
            // it to the one path that was missed - it is not a new design.
            //
            // STILL RETURNS FALSE when nothing at all can be resolved, so a genuine "no process"
            // halts loudly instead of being quietly guessed at.
            if (!servicer.CanAnswerStopOnSomeMessage)
                return false; // no activation message anywhere - not ours to take

            // MAKE THE RESCUE VISIBLE. When the global was clear and only the map saved this
            // call, say so on the trail.
            //
            // THIS IS THE NORMAL CONTRACT, NOT AN ANOMALY - SETTLED BY MEASUREMENT 2026-08-27.
            // An earlier version of this comment claimed an OPEN question here: that a
            // restart-tail is supposed to SET the field, so a call arriving with it clear right
            // after a restart was an unexplained transition. THAT WAS WRONG and is struck. Every
            // rescue observed on the lane that produced the bug follows an ANSWER, never a
            // restart-tail - the answer clears the field BY DESIGN (see ActiveProcessMessage's
            // contract) and the process then legitimately makes its next call with it at zero.
            // The three rescues in that run were CODE-COVERAGE printing its welcome one character
            // at a time - 'a', ' ', 'm' - each following the answer to the preceding MON 2B.
            //
            // The claim was built by grepping an append-only log twice instead of reading the
            // region once in order; the tell was being able to name which events happened but not
            // which followed which. Recorded here because the refutation is worth more than the
            // guess was: do not re-open this without a trail read in sequence.
            //
            // The line still logs, because a rescue on a call that does NOT follow an answer
            // would be a real finding - and a silent fallback would bury it.
            if (servicer.ActiveProcessMessageAddress == 0)
            {
                // NAME THE PROCESS THE CALL IS ACTUALLY TAKEN ON, which means reading the SAME
                // field the guard and the selector read - servicer.TrapProcessX5Cpu - and not the
                // bridge's own _loadedX5Cpu. The two are mirrored (NoteLoadedProcess pushes one
                // into the other) so they agree in the normal case, but a diagnostic that reads a
                // DIFFERENT source from the behaviour it reports is only correct until they
                // diverge - and that divergence is exactly the condition this line exists to
                // catch. The guard was deliberately built to ask the same question as the
                // selector so it could not drift; the log must be held to the same rule, or it
                // becomes a confident and wrong witness at the one moment it is needed.
                int rescuedFor = servicer.TrapProcessX5Cpu;
                NoteMonCall($"  MSG-RESCUE MON {System.Convert.ToString(monNumber, 8)}B: "
                    + $"ActiveProcessMessageAddress was 0, taking the call on process "
                    + $"{rescuedFor}'s own message "
                    + $"0x{(rescuedFor >= 0 ? servicer.GetProcessMessageAddress((ushort)rescuedFor) : 0u):X8}"
                    + (rescuedFor != _loadedX5Cpu
                        ? $" [NOTE: bridge _loadedX5Cpu={_loadedX5Cpu} DISAGREES - mirror is stale]"
                        : string.Empty));
            }

            if (argCount > 16)
                argCount = 16; // the microcode's slot limit [V CALL_MON argc check]

            uint[] values = new uint[argCount];
            // RESOLVE THE WRITE-BACK TARGETS NOW, WHILE THE CALLER IS STILL MAPPED.
            //
            // SINTRAN echoes these same operand addresses back in the restart record, and
            // ApplyRestartWriteBack then stores into them - but by that time the CPU may be
            // running a DIFFERENT process. Measured: the swapper calls MON 377B with operands
            // at 0x080240B0/0x080240B4, the cpu-stat domain page-faults before the answer
            // arrives, and the write-back is applied with the DOMAIN mapped. In the domain's
            // address space those addresses are segment 1 / PST entry 12, which is unmapped,
            // so the store faults, the trap is declined (the answer already consumed
            // ActiveProcessMessageAddress) and the run dies.
            //
            // The invariant the hardware keeps is "the address means what it meant when the
            // process handed it over". Translating here preserves it without depending on who
            // is mapped later - and it is the same instant we already read the operand values
            // through the caller's mapping, so if one works the other does.
            //
            // TryTranslateDataForInspection never traps: an operand we cannot translate simply
            // gets no cached entry, and the write-back falls back to the virtual path.
            int wbSlot = WriteBackSlot();
            uint[] _writeBackLogical = new uint[argCount];
            uint[] _writeBackPhysical = new uint[argCount];
            int _writeBackCount = 0;
            for (uint k = 0; k < argCount; k++)
            {
                uint addr = argAddresses != null && k < argAddresses.Length ? argAddresses[k] : 0;
                // Address 0 = missing/unused slot: record 0, don't fault on it.
                values[k] = addr != 0 ? cpu.ReadVirtualMemory32(addr) : 0;
                if (addr != 0 && cpu.TryTranslateDataForInspection(addr, out uint physical))
                {
                    _writeBackLogical[_writeBackCount] = addr;
                    _writeBackPhysical[_writeBackCount] = physical;
                    _writeBackCount++;
                }
            }
            _writeBackLogicalByProcess[wbSlot] = _writeBackLogical;
            _writeBackPhysicalByProcess[wbSlot] = _writeBackPhysical;
            _writeBackCountByProcess[wbSlot] = _writeBackCount;
            _lastMonNumber = monNumber;
            _lastDvinstBufferLogical = monNumber == 0x143 && argCount >= 4 && argAddresses != null && argAddresses.Length >= 4
                ? argAddresses[3] : 0u;

            // D4 diagnostic: the swapper's MON 377B is how it ASKS SINTRAN for the SWPINFO physical
            // address, which SINTRAN must write back into DSEG 0x240B4 before the swapper's RIOM can
            // use it (carve: `call MON 377B,$4,...,$1000440260,$1000440264,b.24` at 0x823F, then
            // `h riom $1000440264,...` at 0x82EE). Record the whole exchange so we can see whether
            // SINTRAN ever returns a non-zero pointer for that cell.
            {
                var sb = new System.Text.StringBuilder();
                sb.Append($"MON {System.Convert.ToString(monNumber, 8)}B argc={argCount} ret=0x{returnAddress:X8}");

                // A1 [2026-09-04]: WHAT DID THE PREVIOUS MONITOR CALL COST? Two numbers, both deltas
                // since the previous stop: ND-100 instructions retired, and host milliseconds.
                //
                // These exist because every verdict this harness produces about a DOM program - "it
                // never completed", "it printed nothing", "it stalled" - is measured against a HOST
                // wall-clock window, and so cannot distinguish a dead machine from a slow one. The
                // harness's own source says exactly that. Measured on the sister lane (task #55): the
                // ND-100 burns ~600M instructions in SINTRAN's nd-500-mon poll loop per command, and
                // one `status` cost 19 minutes - at which rate a program making 27 monitor calls
                // cannot finish inside any window we have ever given it.
                //
                // So: print the cost per call, and "did not complete" becomes checkable arithmetic
                // rather than an inference from silence. A large instrs-per-call with the ND-100 at
                // PIL 0 means SINTRAN is idling, not computing - a different fault from a large one
                // with the ND-100 busy.
                {
                    ulong nd100Now = RetroCore.CPU.ND100.CpuND100.DiagTotalInstructions;
                    long hostNowMs = _monCostClock.ElapsedMilliseconds;
                    if (_monCostPrimed)
                    {
                        // Record the row as well as printing it - see MonitorCallCostTable.
                        _monCostMon.Add(monNumber);
                        _monCostInstrs.Add(nd100Now - _monCostLastNd100Instrs);
                        _monCostMs.Add(hostNowMs - _monCostLastHostMs);
                        sb.Append($" | COST since previous stop: nd100Instrs={nd100Now - _monCostLastNd100Instrs}"
                                  + $" hostMs={hostNowMs - _monCostLastHostMs}");
                    }
                    else
                    {
                        // FIRST call has no previous stop to subtract from. Say so rather than
                        // printing a delta measured from an arbitrary zero, which would read as a
                        // real (and enormous) cost and would be the whole boot, not this call.
                        sb.Append(" | COST since previous stop: (first stop - no baseline)");
                        _monCostPrimed = true;
                    }
                    _monCostLastNd100Instrs = nd100Now;
                    _monCostLastHostMs = hostNowMs;
                }

                // WHAT DOES THE MICROCODE OWE THIS ONE? SAY IT ON EVERY LINE.
                //
                // The role tracker in the servicer already logs a first-sighting line through
                // IServicerHost.ServicerLog, and that goes to the device Log() - which is off in
                // a boot run, so not one MON-ROLE line appeared in a 23-minute LED capture. A
                // diagnostic that writes where nobody reads is the same as no diagnostic: this
                // is the fourth time on this lane that a probe was armed somewhere other than
                // the lane being measured.
                //
                // So the answer is stamped on the MON trail itself, which is the file we
                // actually open. Classify() is a pure switch - no state, no allocation - so it
                // is safe on every call.
                //
                // WHAT THE TAG MEANS. The ND500 microcode special-cases exactly three MON
                // numbers, 504B/511B/512B, and the special case is an inline copy of the user
                // buffer into the message BEFORE the stop - never an answer. Everything else is
                // Forwarded: it stops and real SINTRAN on the ND-100 answers it. Seeing
                // Forwarded on a line is the NORMAL, CORRECT outcome, not a gap.
                // PASS THE CPU'S ACTUAL GENERATION, not a literal - 2026-09-04.
                //
                // BEHAVIOUR-NEUTRAL TODAY, ON PURPOSE. `Classify` names a `generation` parameter and
                // documents it as distinguishing the ND500 carve from the ND-5000/B30 claims, but
                // its body never reads it - both generations deliberately get the same treatment.
                // So this changes no output now.
                //
                // It is changed anyway because the literal was a LATENT TRAP: this bridge serves the
                // OCTOBUS/ND-5000 lane as well, and the moment anyone gives that parameter meaning,
                // an ND-5000 run would silently classify as ND-500 and the line would read
                // authoritative while being wrong. `cpu.Generation` is set from the servicer in
                // AttachRealCpu precisely so there is one authority for this, and line 665 of this
                // same file already reads it.
                Nd500MonMicrocodeRole ucodeRole = Nd500MonRoles.Classify(monNumber, cpu.Generation);
                sb.Append($" | UCODE-ROLE={ucodeRole}");
                if (monNumber < Nd500MonRoles.MonNumberSpan && !_ucodeRoleSeen[monNumber])
                {
                    // First sighting of this number carries the evidence, once. A program that
                    // makes thousands of identical calls must not put the citation on all of
                    // them - that is how the DMEMRD stall buried its own evidence in a 12 MB log.
                    _ucodeRoleSeen[monNumber] = true;
                    sb.Append($"  <== FIRST {System.Convert.ToString(monNumber, 8)}B: {Nd500MonRoles.Describe(monNumber, ucodeRole)}");
                }
                sb.Append($" X5CPU={_loadedX5Cpu}");   // WHOSE call - swapper (0) or domain (1)
                for (uint k = 0; k < argCount; k++)
                {
                    uint addr = argAddresses != null && k < argAddresses.Length ? argAddresses[k] : 0;
                    sb.Append($" | [{k}] @0x{addr:X8}=0x{values[k]:X8}");
                    // PRINTABLE RENDERING - this is how the program's OUTPUT becomes visible.
                    // cpu-stat emits its report through monitor calls, so the characters are
                    // sitting in these operands. Logging them only as hex means the report can
                    // stream past in full and still read as "no output". Both the low byte and
                    // the whole 32-bit word are checked, because a call may pass one character
                    // or pack several.
                    uint v = values[k];
                    char c0 = (char)(v & 0xFF);
                    if (c0 >= 0x20 && c0 < 0x7F) sb.Append($" '{c0}'");
                    else if (c0 == 0x0A) sb.Append(" '\n'");
                    else if (c0 == 0x0D) sb.Append(" '\r'");
                    if (v > 0xFF)
                    {
                        var pr = new System.Text.StringBuilder(4);
                        for (int shift = 24; shift >= 0; shift -= 8)
                        {
                            char cc = (char)((v >> shift) & 0xFF);
                            pr.Append(cc >= 0x20 && cc < 0x7F ? cc : '.');
                        }
                        sb.Append($" \"{pr}\"");
                    }

                    // STRING ARGUMENTS, ON DEMAND. A file name reaches SINTRAN as a STRING, and
                    // the hex above cannot show it: the cell holds either the first word of the
                    // text or a pointer to it, and neither reads as a name. Measured cost of not
                    // having this, 2026-08-27: LED died on MON 412B FSCNT with file number 64,
                    // and the trail could not say WHICH FILE that was - the one fact needed to
                    // decide whether NO SUCH PAGE was the program's fault or the pack's.
                    //
                    // Off unless ND500_MON_STRINGS=1, because it reads memory on every argument
                    // of every call and this trail already runs to megabytes.
                    if (_monStringDump)
                    {
                        AppendStringIfAny(sb, $"[{k}]@", addr);
                        AppendStringIfAny(sb, $"[{k}]->", v);

                        // THE COMPANION POINTER - C3, 2026-09-04. An ND-500 monitor-call argument is
                        // a PAIR: the value at the slot, and an address one word later. MEASURED from
                        // the ARG-WINDOW dump of a MON 50B OPEN (run328/329/316):
                        //
                        //   0x08001474 = 0x00000097   <== arg[2] value
                        //   0x08001478 = 0x08001484       companion pointer
                        //   0x08001484 = "LEDINIT-A:INIT'"
                        //
                        // Neither line above can find that name where it belongs: `@` starts at the
                        // slot and only reaches it by running 0x18 bytes past the end of the
                        // argument, and `->` follows the VALUE (0x97), which is not an address. So
                        // the one read that lands exactly on the string was the one not being made.
                        //
                        // GRADE: `[V]` for this call's layout, read out of the window dump; `[D]`
                        // that every ND-500 monitor-call argument uses the same +4 pairing. It is
                        // printed with its own label rather than replacing anything, so if the
                        // pairing does not hold for some call the line shows that instead of
                        // asserting a name that is not there.
                        if (cpu.TryTranslateDataForInspection(addr + 4u, out uint pairPhys))
                        {
                            uint companion = cpu.ReadPhysicalWord32ForInspection(pairPhys);
                            AppendStringIfAny(sb, $"[{k}]pair->", companion);
                        }
                    }
                }

                // ALWAYS name the file for file-MON calls, so the trail never leaves a MON 50B/221B
                // filename argument as an undecoded hex word - the "what did it open?" question that
                // cost a dozen boot runs on NC-A06 (the console showed "" while NC actually passed
                // "A:LIST"). The string sits behind the COMPANION pointer one word after the slot
                // (the ND-500 argument pairing), and it lives in a LOW segment-0 buffer, so we read
                // with allowLow. Inspection primitives only - translate-first, cannot fault.
                if (argAddresses != null && (monNumber == 0x28 || monNumber == 0x91))
                {
                    // MON 50B OPEN: arg[2]=FileName, arg[3]=FileType. MON 221B CRALF: arg[0]=FileName.
                    int[] nameArgs = monNumber == 0x28 ? new[] { 2, 3 } : new[] { 0 };
                    string[] labels = monNumber == 0x28
                        ? new[] { " OPENname=", " type=" }
                        : new[] { " CREATEname=" };
                    for (int n = 0; n < nameArgs.Length; n++)
                    {
                        int ai = nameArgs[n];
                        if (argAddresses.Length > ai
                            && cpu.TryTranslateDataForInspection(argAddresses[ai] + 4u, out uint companionPa))
                        {
                            uint companion = cpu.ReadPhysicalWord32ForInspection(companionPa);
                            AppendStringIfAny(sb, labels[n], companion, allowLow: true);
                        }
                    }
                }

                // MON 317B UECOM (execute a SINTRAN command) and MON 54B (delete file) carry ONE
                // string argument in the same shape: arg[0] is a {maxlen, pointer} descriptor, the
                // text sits behind the companion pointer one word after the slot, 0x27-terminated
                // (nd500x mon_317B_ExecuteCommand.c, mapped from NC-A06: "NC-A", "CAT-CAT5-B").
                // NC-A06 hands its CODE GENERATOR to SINTRAN through 317B after "semantic check: ok",
                // and under real SINTRAN the console answered '"" / AMBIGUOUS FILE NAME' twice with
                // no decode of what was asked - so decode it here, like OPENname. [2026-09-09]
                if (argAddresses != null && (monNumber == 0xCF || monNumber == 0x2C) && argAddresses.Length > 0
                    && cpu.TryTranslateDataForInspection(argAddresses[0] + 4u, out uint cmdCompanionPa))
                {
                    uint cmdCompanion = cpu.ReadPhysicalWord32ForInspection(cmdCompanionPa);
                    AppendStringIfAny(sb, monNumber == 0xCF ? " UECOMcmd=" : " DELETEname=", cmdCompanion, allowLow: true);
                }

                // THE RAW LAYOUT ACROSS THE ARGUMENT SLOTS.
                //
                // WHY THE STRING DUMP ABOVE IS NOT ENOUGH, measured on run328: it reports the
                // LONGEST PRINTABLE RUN IN A WINDOW, not text at the address, and MON 50B's slots
                // are 8 bytes apart - so their windows overlap and all four printed the SAME name,
                // "LEDINIT-A:INIT". That reads as "the name is at every argument" and means only
                // "the name is somewhere in this neighbourhood".
                //
                // And the half that would have decided it cannot run: AppendStringIfAny returns
                // early for any address below 0x08000000, so a suspect value like 0x97 is SKIPPED
                // rather than reported - an absent line there is the probe declining, not evidence.
                //
                // A raw word dump has neither property. It shows where the name actually starts,
                // what each slot holds, and whether a slot is a 4-byte value or half of a wider
                // descriptor - which is the open question for MON 50B's STR arguments (BUGS.md B12).
                //
                // Inspection primitives ONLY, never ReadVirtualMemory32: the string helper's own
                // comment records an LED run KILLED by a probe that took the normal data path and
                // raised a real page fault mid-monitor-call. Nothing here can fault by construction.
                if (_monStringDump && argAddresses != null && argCount > 0)
                {
                    uint lo = uint.MaxValue, hi = 0;
                    for (uint k = 0; k < argCount && k < argAddresses.Length; k++)
                    {
                        uint a = argAddresses[k];
                        if (a < 0x08000000u || a >= 0x10000000u) continue;   // same guard as the string probe
                        if (a < lo) lo = a;
                        if (a > hi) hi = a;
                    }
                    if (lo != uint.MaxValue)
                    {
                        // One slot's width either side, so a descriptor that starts before the
                        // first argument or runs past the last is visible rather than clipped.
                        uint from = lo >= 16u ? lo - 16u : 0u;
                        uint to = hi + 16u;
                        sb.Append($"{System.Environment.NewLine}    ARG-WINDOW 0x{from:X8}..0x{to:X8}:");
                        for (uint a = from; a <= to; a += 4)
                        {
                            if (!cpu.TryTranslateDataForInspection(a, out uint phys))
                            {
                                sb.Append($"{System.Environment.NewLine}      0x{a:X8} = (unmapped)");
                                continue;
                            }
                            uint w = cpu.ReadPhysicalWord32ForInspection(phys);
                            var pr = new System.Text.StringBuilder(4);
                            for (int shift = 24; shift >= 0; shift -= 8)
                            {
                                char cc = (char)((w >> shift) & 0xFF);
                                pr.Append(cc >= 0x20 && cc < 0x7F ? cc : '.');
                            }
                            // Mark which words ARE argument slots, so the layout can be read
                            // without counting offsets by hand.
                            string mark = string.Empty;
                            for (uint k = 0; k < argCount && k < argAddresses.Length; k++)
                                if (argAddresses[k] == a) mark = $"   <== arg[{k}]";
                            sb.Append($"{System.Environment.NewLine}      0x{a:X8} = 0x{w:X8}  \"{pr}\"{mark}");
                        }
                    }
                }
                // The four by-reference cells above are the SWAPPER-SIDE namespace (its own
                // 0..34B dispatch, landing at DSEG 0x240B0). SINTRAN's SWPDECODER decides on a
                // DIFFERENT field - SWPFU in the mailbox message - so an "illegal monitor call
                // number" answer has no visible cause unless SWPFU is logged too. MEASURED: two
                // consecutive 377B calls with byte-identical arguments got opposite answers.
                // 0o377 = N5SWAP, the swapper's private call outward to SINTRAN.
                if (monNumber == 0xFF)
                {
                    // LOG THE MESSAGE THE ANSWER WILL ACTUALLY USE, NOT THE GLOBAL.
                    //
                    // This used to print ActiveProcessMessageAddress alone. Since the answer now
                    // resolves to the RUNNING process's own message, printing only the global
                    // reports a message the answer never touches - and on 2026-08-25 that made a
                    // post-fix run look as though two calls were still going to the wrong message
                    // when they were not. A field that names something other than what happened is
                    // worse than no field. Print BOTH, and read SWPFU/SWPST off the one that is
                    // actually used, or those decode against the wrong process's message.
                    uint owned = _loadedX5Cpu >= 0
                        ? servicer.GetProcessMessageAddress((ushort)_loadedX5Cpu) : 0u;
                    uint active = servicer.ActiveProcessMessageAddress;
                    uint used = owned != 0 ? owned : active;
                    if (used != 0)
                        sb.Append($" | SWMSG@0x{used:X8} SWPFU=0x{servicer.Messages.ReadMessageSwpfu(used):X4}"
                            + $" SWPST=0x{servicer.Messages.ReadMessageSwpst(used):X4}"
                            + (owned != 0 && active != owned ? $" (global was 0x{active:X8})" : ""));
                    else
                        sb.Append(" | SWMSG=(none)");

                    // TRAPN OF EVERY PROCESS MESSAGE, per call. SWPST above is only the
                    // HIGH BYTE of this (5ACTSWAPPER, MP-P2-N500.NPL:2875-2883), and 145047
                    // strips TRAPN back to its low byte once a message has been served. So a
                    // reason that was packed correctly and then consumed looks IDENTICAL at a
                    // gate boundary to one that was never packed - both read 0x0026. Printing
                    // it on every call is what separates them: the strip is visible as
                    // 0x0A26 -> 0x0026 between two consecutive lines.
                    for (int px = 0; px < 2; px++)
                    {
                        uint pmsg = servicer.GetProcessMessageAddress((ushort)px);
                        if (pmsg != 0)
                            sb.Append($" | x5={px}@0x{pmsg:X8} TRAPN=0x{servicer.Messages.ReadMessageTrapn(pmsg):X4}"
                                + $" N5STAraw=0x{servicer.Messages.ReadMessageN5StaRaw(pmsg):X4}"
                                // MICFU decides WHICH arm of SINTRAN swapper activation runs
                                // (MP-P2-N500.NPL:145040) and only ONE of the two arms self-clears,
                                // so it belongs on the SAME line as TRAPN rather than in a separate
                                // dump - the point is to compare them per call. See ReadMessageMicfu.
                                + $" MICFU=0x{servicer.Messages.ReadMessageMicfu(pmsg):X4}"
                                // SPFLA vectors DECOMESS PAST the STOPR dispatch when non-zero
                                // (135161-135165 "A=:P"), so it outranks STOPR as an explanation
                                // for a monitor-call stop being handled as a trap. Both printed.
                                + $" STOPR=0x{servicer.Messages.ReadMessageStopr(pmsg):X4}"
                                + $" SPFLA=0x{servicer.Messages.ReadMessageSpfla(pmsg):X4}"
                                // NUMPA sits at 0o12, immediately after STOPR, and N100A is stored
                                // as a DOUBLE across both - so NUMPA says whether a 32-bit address
                                // write landed on the pair or only STOPR was disturbed.
                                + $" NUMPA=0x{servicer.Messages.ReadMessageNumpa(pmsg):X4}"
                                + $" MCNO=0x{servicer.Messages.ReadMessageMcno(pmsg):X4}"
                                + (px == 1 && servicer.StopRecordTrace.Length > 0
                                    ? " | " + servicer.StopRecordTrace : "")
                                // HSWPI is zeroed ONLY by LNEWSWAP error arm (135551), so non-zero
                                // vs zero says whether that arm ever ran. See ReadMessageSwpinfo.
                                //
                                // IT IS A DOUBLE, NOT AN INTEGER. Every access in the NPL is a
                                // double instruction (133654/145006 STDTX, 135470 LDDTX), and
                                // 145006 stores CMSGTOSW, which 144766-144774 builds via CNVWADR
                                // from (5MBBANK, word offset) into a 32-bit ABSOLUTE WORD address.
                                // So HSWPI+0 is the HIGH halfword and HSWPI+1 the LOW.
                                // Checkable on our own addresses:
                                //   0x00420D30 / 2 = 0x00210698 -> high 0x0021 low 0x0698 (swapper)
                                //   0x00420E30 / 2 = 0x00210718 -> high 0x0021 low 0x0718 (domain)
                                // BOTH share high 0x0021, so printing only the high half can never
                                // tell the two messages apart - it is the same constant for every
                                // message in the MPM. The LOW half is the discriminator, and the
                                // resolved byte address is what CSWPM actually points at, which is
                                // where MICFU/N5STA are read from at 135601 and 145035.
                                + $" HSWPI=0x{servicer.Messages.ReadMessageSwpinfo(pmsg):X4}"
                                + $"{servicer.Messages.ReadMessageSwpinfoLow(pmsg):X4}"
                                + $"->0x{(((uint)servicer.Messages.ReadMessageSwpinfo(pmsg) << 16) | servicer.Messages.ReadMessageSwpinfoLow(pmsg)) * 2u:X8}");
                    }

                    // ONE-SHOT swap-fifo header scan. The ND500 host returns
                    // MailboxHeaderBase=0, so the header must be FOUND rather than addressed;
                    // the scan validates every candidate by decoding X5SWB into the MPM window.
                    // Once per run - the answer cannot change, and scanning per call would
                    // swamp the trail.
                    if (!_fifoScanned)
                    {
                        _fifoScanned = true;
                        try { sb.Append(servicer.Messages.ScanForSwapFifoHeader()); }
                        catch (System.Exception ex)
                        {
                            // A diagnostic must never turn a measurable failure into a crash.
                            sb.Append(" | FIFO-SCAN: unavailable (" + ex.GetType().Name + ")");
                        }
                    }

                    // Per-call fifo state. Cheap (three reads) and it is the TIMELINE that
                    // matters - a one-shot read samples boot, not the stall.
                    // WHICH MESSAGE THE ANSWER WILL LAND ON. SINTRAN gates the whole swapper
                    // decode on this: MP-P2-N500.NPL:137244 "IF X=SWMSG THEN CALL SWPDECODER",
                    // and the ELSE arm just writes a status and restarts the process WITHOUT
                    // decoding anything (137256 "A:=25; CALL WN5STATUS", 137260 CALL 5RRTWT,
                    // then GO NXTMSG). So a MON 377B answered on any message other than SWMSG
                    // is answered and restarted but never decoded - which would leave SWPFU at
                    // 0, LNEWSWAP unreachable and HSWPI never cleared, exactly as measured.
                    //
                    // Printed on the trail rather than through NoteMessage on purpose: that
                    // helper writes an in-memory ring, NOT this file, so grepping the trail for
                    // its divergence lines finds nothing whether or not a divergence happened.
                    sb.Append(" | ACTIVE-MSG=0x").Append(servicer.ActiveProcessMessageAddress.ToString("X8"));
                    // Doorbell-time N5STA, the ONE sample CHN5STATUS actually branches on.
                    sb.Append(" | DOORBELL#").Append(servicer.DoorbellCount)
                      .Append(" n5sta0=0x").Append(servicer.DoorbellN5Sta0.ToString("X4"))
                      .Append(" n5sta1=0x").Append(servicer.DoorbellN5Sta1.ToString("X4"));

                    try { sb.Append(servicer.Messages.ReadSwapFifoState()); }
                    catch (System.Exception)
                    {
                        // deliberately silent: never let a diagnostic break the run
                    }

                    // ...and the SWAPPER-SIDE cells in the SAME line, so the two namespaces can be
                    // COMPARED per call instead of argued about. They already appear sometimes as
                    // by-reference arg [1], but only when the call's argument layout happens to
                    // include them - the argc=7 form does not, so the comparison silently loses
                    // half its rows. Log them unconditionally.
                    AppendSwapperFnCells(sb, used);
                    AppendTableAState(sb);
                }
                NoteMonCall(sb.ToString());
            }

            // Same at a monitor-call stop: the process parks here until SINTRAN answers.
            SaveLoadedProcessContextOnStop("monitor-call stop");

            // CALL-SITE PROBE [2026-09-12]: [FSCNT-ENTRY] (top of AnswerMonitorCallStopLocked) never
            // fired for the 412B on the forwarded lane, yet [412B-PATH] proves the SINK branch (this
            // OnMonitorCall) IS taken. Reading found no early return between the guard and here - so
            // this pins whether OnMonitorCall actually reaches the AnswerMonitorCallStop call for the
            // 412B and what monNumber it passes (Console so it surfaces like [412B-PATH]).
            if (monNumber == 0x10A)
                RetroCore.Common.Logger.Log($"[412B-ONMON] reached AnswerMonitorCallStop call site: monNumber=0x{monNumber:X} argc={argCount}", RetroCore.Common.Logger.LogLevel.Device);

            bool forwarded = servicer.AnswerMonitorCallStop(returnAddress, monNumber, argCount, argAddresses, values);

            if (monNumber == 0x10A)
                RetroCore.Common.Logger.Log($"[412B-ONMON] AnswerMonitorCallStop returned forwarded={forwarded}", RetroCore.Common.Logger.LogLevel.Device);

            if (forwarded)
                MonitorCallStopsForwarded++; // count only calls that actually left for the ND-100
            return forwarded;
        }

        /// <summary>
        /// ND500_MON_STRINGS=1 turns on the string rendering of monitor-call arguments.
        /// Read once - an environment lookup per argument of every MON call would show up.
        /// </summary>
        private static readonly bool _monStringDump =
            System.Environment.GetEnvironmentVariable("ND500_MON_STRINGS") == "1";

        /// <summary>Longest run of text reported for one argument. SINTRAN file names cap at 64.</summary>
        private const int MonStringMaxChars = 72;

        /// <summary>
        /// Append <c>label"text"</c> when <paramref name="address"/> looks like it points at a
        /// SINTRAN string, and append nothing at all when it does not.
        /// </summary>
        /// <remarks>
        /// SILENT ON ANYTHING THAT IS NOT CLEARLY TEXT. Almost every argument is a number, so a
        /// helper that printed something for all of them would double the size of the trail to
        /// say nothing. It reports only when it finds at least two printable characters before a
        /// terminator - so a name shows up and an integer does not.
        ///
        /// SINTRAN terminates a string with an APOSTROPHE (0x27), not a NUL. Both end the scan,
        /// and so does any byte outside printable ASCII.
        ///
        /// A DIAGNOSTIC MUST NEVER FAIL THE RUN IT IS DIAGNOSING. The address comes from guest
        /// memory and may be nonsense, so the read is bounded to the ND-500 virtual range, done
        /// a word at a time, and wrapped: any fault is swallowed and whatever was read so far is
        /// reported. This is the same rule the gate-file writer follows.
        /// </remarks>
        /// <param name="sb">Line being built.</param>
        /// <param name="label">Short prefix naming which argument, and whether direct or followed.</param>
        /// <param name="address">Candidate ND-500 virtual address of the text.</param>
        /// <param name="allowLow">True also takes addresses below segment 1, down to 0x40.</param>
        private void AppendStringIfAny(System.Text.StringBuilder sb, string label, uint address, bool allowLow = false)
        {
            // Segment 1 of the domain lives at 0x08000000; anything outside that neighbourhood
            // is a count or a flag, not a pointer worth chasing.
            // allowLow (or ND500_MON_STRINGS_LOW=1) also chases LOW addresses (0x40..): NC-A06 puts
            // its MON 50B filename descriptor + string in a low segment-0 buffer (~0x4A8), which the
            // default guard skips - so a name that opened as "" could never be seen. Safe: the reader
            // below translates first and gives up on anything unmapped, so it cannot fault.
            uint _minStrAddr = (allowLow || System.Environment.GetEnvironmentVariable("ND500_MON_STRINGS_LOW") == "1") ? 0x40u : 0x08000000u;
            if (address < _minStrAddr || address >= 0x10000000u) return;

            var text = new System.Text.StringBuilder(MonStringMaxChars);
            var run = new System.Text.StringBuilder(MonStringMaxChars);

            // WHERE the winning run was found, in bytes from `address` - C3, 2026-09-04.
            //
            // The longest-run scan below is deliberate (see its own note) and is NOT being undone:
            // reverting it would restore the 2026-08-27 failure where a name behind a length byte
            // reported as nothing at all. What it lacked was a way to tell the reader that the text
            // is not AT the address in the label.
            //
            // MEASURED, run328/329/316: a MON 50B line read
            //   [1]@"LEDINIT-A:INIT"  [2]@"LEDINIT-A:INIT"  [3]@"LEDINIT-A:INIT"
            // - ONE file name pinned on THREE different arguments, one of which holds 0x00000003 and
            // is not text at all. The window is wide enough to run past the end of an argument and
            // into a string belonging to another, and nothing in the output said so. It produced a
            // wrong reading of MON 50B's argument layout that survived until the ARG-WINDOW dump
            // underneath was read.
            //
            // Printing the offset makes the annotation self-checking: three arguments reporting the
            // same name at offsets +0x18/+0x10/+0x08 are visibly ONE string 8 bytes apart, not three.
            int runStart = 0;
            int textStart = -1;

            try
            {
                for (int i = 0; i < MonStringMaxChars; i += 4)
                {
                    // TRANSLATE FIRST, AND GIVE UP IF IT WILL NOT TRANSLATE.
                    //
                    // The first version of this called cpu.ReadVirtualMemory32 here, and that is
                    // the NORMAL data path: an unmapped address raises a real page fault inside
                    // the CPU, in the middle of servicing a monitor call. A try/catch does not
                    // undo that - the fault state is already set by the time anything is thrown.
                    //
                    // MEASURED 2026-08-27: with the probe on, an LED run died at
                    // "*** FATAL SYSTEM ERROR *** The Swapper stopped" with a PAGE FAULT at a
                    // logical address the program never touches. The probe was reading operand
                    // values as if they were pointers, and the swapper's operands are numbers.
                    // A diagnostic that changes the run it is measuring is worse than none.
                    //
                    // TryTranslateDataForInspection never traps - it answers false instead - and
                    // ReadPhysicalWord32ForInspection then reads real memory with the MMU out of
                    // the picture entirely. Nothing here can fault, by construction rather than
                    // by being caught.
                    if (!cpu.TryTranslateDataForInspection(address + (uint)i, out uint physical))
                        break;

                    uint word = cpu.ReadPhysicalWord32ForInspection(physical);
                    for (int shift = 24; shift >= 0; shift -= 8)
                    {
                        char ch = (char)((word >> shift) & 0xFF);

                        // LONGEST PRINTABLE RUN IN THE WINDOW, not "text starting at byte 0".
                        //
                        // The first version stopped at the first non-printable byte, so it could
                        // only ever see a string that begins exactly at the argument address.
                        // MEASURED 2026-08-27: on MON 50B OPEN that reported nothing at all for
                        // every argument - which reads as "no text here" when it may only mean
                        // "no text at offset zero". A length byte, a descriptor word or any
                        // padding in front is enough to hide the name completely.
                        //
                        // Scanning the whole window and keeping the longest run finds the name
                        // wherever it sits, and the run-length floor below keeps integers out.
                        if (ch == (char)0x27 || ch < 0x20 || ch >= 0x7F)
                        {
                            if (run.Length > text.Length) { text.Clear(); text.Append(run); textStart = runStart; }
                            run.Clear();
                            continue;
                        }
                        // Remember where this run began, so the winner can report its offset.
                        if (run.Length == 0) runStart = i + (3 - (shift >> 3));
                        run.Append(ch);
                    }
                }
                if (run.Length > text.Length) { text.Clear(); text.Append(run); textStart = runStart; }
            }
            catch (System.Exception)
            {
                // Belt and braces only - the translate above is what actually keeps this safe.
                // Keep whatever was decoded and say nothing about the failure.
            }

            // THREE, not two. Two printable bytes happen constantly inside ordinary integers -
            // 0x00204100 renders as " A" - and a trail full of those is worse than no trail.
            // The offset is part of the claim, not decoration: without it the label asserts the text
            // is at `address`, which is exactly the thing that was wrong. +0x0 prints too, so a
            // reader never has to wonder whether a missing offset means zero or means unknown.
            if (text.Length >= 3)
                sb.Append($" {label}+0x{(textStart < 0 ? 0 : textStart):X}\"{text}\"");
        }
    }
}
