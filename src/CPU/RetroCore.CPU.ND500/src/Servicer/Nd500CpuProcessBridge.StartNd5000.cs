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
    // Starts a process on an ND-5000.
    public sealed partial class Nd500CpuProcessBridge
    {
        /// <summary>
        /// R2b: SAMSON start - load the per-process context block (the
        /// microcode's NEWCNTXT/CNTXTLOAD, field map [V] in
        /// CNTXT-BLOCK-DECODE-2026-07-17.md) and arm/wake the CPU. Declines
        /// (false = servicer answers the visible placeholder way) when the
        /// block is uninitialized (P == 0) - SINTRAN places the context via
        /// 14B RESIWR / direct MPM-window writes before starting.
        /// </summary>
        public bool OnStartProcessND5000(uint msgByteAddress, ushort micfu, uint ctxNd500ByteAddress)
        {
            if (DeferIfCpuBusyWithAnotherProcess(msgByteAddress))
                return true;
            if (TryResumePreempted(msgByteAddress))
                return true;

            // R2-6, SAMSON shape: until CNTXTSAVE-on-stop exists (gap R2-5) the
            // context BLOCK goes stale the moment the process runs - the live
            // register state IS the context. A 25B trap-continue on a parked
            // process therefore resumes in place; reloading the stale block
            // would rewind P to the original entry point [D - more faithful
            // than a reload until the save path lands].
            // ...BUT ONLY FOR THE PROCESS THE MESSAGE NAMES. Measured 2026-08-25 on the
            // gate5R write trail: this fast path un-parked whatever process the CPU happened
            // to hold, without checking X5CPU. SINTRAN sent 25B 3TRACO for the DOMAIN
            // (X5CPU=1, requester block 0x00420E30, seq #422/423) while the process parked on
            // a MON 377B was the SWAPPER (X5CPU=0) - so a trap-continue addressed to cpu-stat
            // resumed the swapper instead.
            //
            // WHY THAT IS A CONTRACT VIOLATION, not a tuning choice: the real microcode's
            // MSG_END (@017412) goes IDLE or moves to the next CHAINED message after a stop -
            // it NEVER continues the stopped process. The only route back is a fresh
            // activation carrying 24B 3MONCO (MSG_CONMC), which delivers FUNCV->X1 and
            // KFLIP->K. Measured consequence: SINTRAN issued 3 restart stamps
            // (3MONCO+3START) while the swapper ran 4 cycles. On the 4th, SINTRAN had taken
            // the EMPTY path (SWMSG HSWPI:=0, SWPIN:=0 at MP-P2-N500.NPL:136057-136062, seq
            // #430-#433) and deliberately did NOT answer - yet the swapper ran anyway, re-read
            // a function cell SINTRAN correctly never refreshed, got reason 0 = MSWFI, and
            // dispatched idx 0, which range-checks a segment id nobody set and returns 0o2067.
            //
            // Same shape as the message-routing bug fixed in 3162853bf: acting on a message
            // that belongs to another process. When the ids differ we fall through to the
            // normal path below, which performs the real context switch.
            if (micfu == (ushort)N5MicroFunction.TrapContinue && (cpu.StopMode & StopMode.WAIT) != 0
                // UNKNOWN IS NOT "DIFFERENT". _loadedX5Cpu stays -1 on paths that never
                // recorded an identity (the Samson start is one), and blocking those broke
                // SamsonTrapContinue_OnParkedProcess_ResumesInPlace_NoStaleReload - it got
                // the stale block P 0x1234 instead of the live 0x3333. So only decline when
                // we KNOW the loaded process and the message names a DIFFERENT one. Same
                // fallback shape as the message-routing fix in 3162853bf, which uses the
                // owned message when identity is known and the global one when it is not.
                // ...AND A 3TRACO NAMING ANOTHER PROCESS IS A SWITCH-AND-RESUME, NOT A DECLINE.
                // Declining outright is as wrong as resuming the wrong process: the fall-through
                // below starts from servicer.LastStartContextAddress - the block of whatever
                // started LAST, not this message's process - and never switches context, so the
                // named process is never resumed at all.
                //
                // MEASURED 2026-08-25 (gate5r-42 deadlock). The page-in COMPLETES: domain faults
                // at 0x08004BD1 (psn 11), SINTRAN serves MSWPFAULT, the swapper issues LSWPAGE
                // for segment 11, the transfer is answered K=0 "Transfer ok", the swapper writes
                // SWPST:=0 (MPM seq #134314), and SINTRAN takes LNEWSWAP's OK arm - stamping the
                // REQUESTER MICFU:=3TRACO (#134338) then N5STA:=MSGN500 (#134340), which is the
                // ND-500 wake path at MP-P2-N500.NPL:980-1006. The wake IS delivered. We ignored
                // it because the message names X5CPU=1 while the swapper (X5CPU=0) was loaded:
                // 1038 faults serviced, then 18 minutes idle with the domain parked on a page
                // that had already arrived.
                //
                // SwitchToProcessIfNeeded saves the loaded process and loads the named one, so
                // the resume lands on the right registers - the same call the monitor-call
                // restart path already makes for this exact reason.
                // (The switch itself returns at once when the named process is loaded AND this
                // CPU was the last to execute it; a copy another CPU has run since is reloaded.)
                && (_loadedX5Cpu < 0
                    || SwitchToProcessIfNeeded(servicer.Messages.ReadMessageX5Cpu(msgByteAddress))))
            {
                // The process becomes active: a trap already pending and enabled in its status
                // is taken before its next instruction. Armed before the WAIT bit is cleared
                // below. (When SwitchToProcessIfNeeded loaded another process just above,
                // StartProcessFromContextBlock has already set the stop mode to NONE.) See
                // CpuND500.TakePendingTrapAtActivation.
                // (Not any more: the switch leaves the CPU stopped - run: false -
                // so clearing WAIT below is what lets it run in both cases.)
                cpu.ArmActivationTrapCheck();
                NoteExecuting();
                cpu.SetStopMode(cpu.StopMode & ~StopMode.WAIT);
                if (cpu.RunThreadActive)
                    cpu.WakeRunThread();
                return true;
            }

            // DECLARE THE DIT BASE BEFORE STARTING - THIS is the ND-5000 start path.
            //
            // [standoff 162] The same block was first placed in OnStartProcess above, and measured
            // ditCfg=False with ObservedDitWrites=13: the guard was satisfied and the code never
            // ran, because the servicer calls ProcessHost.OnStartProcessND5000 on this generation,
            // not OnStartProcess. This file holds two parallel start paths and the classic one is
            // the trap - the same shape as instrumenting the classic PHYSWR arm while the octobus
            // copy family goes through PerformOctobusBlockCopy.
            //
            // StartProcessFromContextBlock fills a zero THA from the DIT, but only when
            // regs.DitConfigured is set, and nothing on this lane ever set it. The base is learned
            // from the trap-config writes themselves, which are MEASURED to arrive before 3START
            // (cache-clear, thirteen PHYSWR, then 3START).
            //
            // Guarded on the WRITE COUNT, not the base value: the correct base here is 0, so
            // "nothing learned" and "the base is zero" are the same number.
            //
            // DeclareDitBase, NEVER SetupDIT - SetupDIT zeroes every 256-byte PCB and would erase
            // the twelve fields SINTRAN just wrote, reproducing THA=0 and reading as "the fix did
            // nothing". Pinned by
            // TestND500_DitBaseZeroIsAValidBase.DeclaringTheBase_DoesNotEraseATableTheGuestWrote.
            if (servicer.ObservedDitWrites > 0 && !cpu.Registers.DitConfigured)
            {
                cpu.DeclareDitBase(servicer.ObservedDitBase);
                NoteMonCall($"  DIT BASE learned from {servicer.ObservedDitWrites} trap-config "
                            + $"write(s): 0x{servicer.ObservedDitBase:X8}");
            }

            // START FINGERPRINT (2026-09-08), the CONTROL twin of the line the microword bridge
            // logs: this lane LOADS the context block (P/L/B/R := block) and the swapper re-runs
            // its init (measured: its first MON 377B after the explicit START-SWAPPER carries
            // FUNCV=0, SWPINFO=0). The microword bridge only unparks the microcode. Same fields,
            // so the two rounds' start records read side by side.
            {
                uint bp = cpu.ReadPhysicalWord32ForInspection(ctxNd500ByteAddress + 0x00);
                uint bl = cpu.ReadPhysicalWord32ForInspection(ctxNd500ByteAddress + 0x04);
                uint bb = cpu.ReadPhysicalWord32ForInspection(ctxNd500ByteAddress + 0x08);
                uint br = cpu.ReadPhysicalWord32ForInspection(ctxNd500ByteAddress + 0x0C);
                NoteMonCall(
                    $"  3START taken (context-block load): msg=0x{msgByteAddress:X8} micfu={System.Convert.ToString(micfu, 8)}B"
                    + $" ctx=0x{ctxNd500ByteAddress:X8} block[P=0x{bp:X8} L=0x{bl:X8} B=0x{bb:X8} R=0x{br:X8}]"
                    + $" cpu-before[P=0x{cpu.regs.PC:X8}] -> StartProcessFromContextBlock");
            }
            if (!cpu.StartProcessFromContextBlock(ctxNd500ByteAddress, run: false))
                return false;

            // LOAD THE LIMITS AND THE TRAP HANDLER THIS PROCESS WAS GIVEN. [standoff 271]
            //
            // The context block sets PS and CED; the domain information table on THAT process
            // segment holds TOS, LL, HL and THA. Measured: the domain's PCB at PST[10] = 0x000D9000
            // carries TOS=0x00000400 and tha=0x08001628, SINTRAN wrote both, and the start path
            // loaded neither - so the domain ran with no stack ceiling and died on its first ENTS
            // ("newB + demand >= TOS" is true for every frame when TOS is zero).
            //
            // It has to happen HERE and not through the DITBASE register: the base is per-process
            // (the swapper's is PST[3] = 0x00074000), so whichever process started last would win.
            //
            // A FAILED LOAD IS REPORTED, NEVER SILENT. Carrying on with whatever the registers held
            // is exactly the behaviour being fixed.
            if (!cpu.LoadDomainStateFromProcessSegment())
            {
                NoteMonCall($"  DOMAIN STATE NOT LOADED - PS={cpu.Registers.PS} could not be "
                    + "resolved through the physical segment table; TOS/LL/HL/THA keep their "
                    + "previous values, which is very likely wrong for this process");
            }
            else
            {
                NoteMonCall($"  domain state from process segment PS={cpu.Registers.PS} "
                    + $"CED={cpu.Registers.CED} base=0x{cpu.Registers.DITBASE:X8}: "
                    + $"TOS=0x{cpu.Registers.TOS:X8} LL=0x{cpu.Registers.LL:X8} "
                    + $"HL=0x{cpu.Registers.HL:X8} THA=0x{cpu.Registers.THA:X8}");
                // THE DIT BYTES THE B30 MICROCODE READS AT CONTEXT LOAD (2026-09-08, ND5000UC
                // run670): TRAPSET reads +0x16/+0x26/+0x3B/+0x48 of the process segment page from
                // CED_TO_DIT's DPA 0x80 and composes the trap-enable word from them. On the
                // microword round they read as zero for the process `run` started and its page
                // fault was reported as "TRAP HANDLER MISSING". This is the control: the same
                // 128 bytes on the macro round, so the rounds can be compared byte for byte.
                {
                    System.Text.StringBuilder dit = new System.Text.StringBuilder();
                    uint ditBase = cpu.Registers.DITBASE;
                    for (uint i = 0; i < 128; i += 4)
                    {
                        if (i % 16 == 0) dit.Append(' ');
                        dit.Append(cpu.ReadPhysicalWord32ForDiagnostics(ditBase + 0x80u + i).ToString("X8"));
                    }
                    NoteMonCall($"  DIT bytes[0x80..0xFF] @0x{ditBase + 0x80u:X8}:{dit}");
                }
            }

            // THE SAMSON START MUST RECORD WHOSE CONTEXT IT JUST LOADED.
            //
            // The classic start does this (see the NoteLoadedProcess call on the ND-500 path);
            // this one never did, and the comment on the 3TRACO fast path above already names
            // the consequence - "_loadedX5Cpu stays -1 on paths that never recorded an identity
            // (the Samson start is one)".
            //
            // MEASURED end to end, standoffs 249-257. With _loadedX5Cpu at -1,
            // SaveLoadedProcessContextOnStop takes its early return at the first MON 377B and
            // DISCARDS the CALLG return address 0x08008255 (run256 prints that twice, verbatim:
            // "CONTEXT SAVE SKIPPED - no loaded process ... IS BEING DISCARDED"). The restart's
            // SwitchToProcessIfNeeded then loads P from the context block, which still holds the
            // ENTRY POINT 0x08000004 - so the swapper re-runs its own initialisation, zeroes
            // SWPINFO at 0x080240B4 (named by a write watch at PC 0x080081B8), reaches MON 377B
            // again with byte-identical arguments, and can never progress. SINTRAN's answer was
            // correct all along; it was being thrown away.
            //
            // The identity comes from the message, the same source the switch two blocks up uses.
            //
            // NOT fixed by making -1 decline: that tolerance is deliberate and is pinned by
            // SamsonTrapContinue_OnParkedProcess_ResumesInPlace_NoStaleReload. The point is to
            // stop -1 ARISING here, so the tolerance still covers genuinely-unknown cases.
            NoteLoadedProcess(servicer.Messages.ReadMessageX5Cpu(msgByteAddress));
            NoteExecuting();

            // The process becomes active: a trap already pending and enabled in the status the
            // context block gave it is taken before its first instruction. Armed here, after
            // every register of the started process is in place. See
            // CpuND500.TakePendingTrapAtActivation.
            cpu.ArmActivationTrapCheck();

            // The last step: from here on the CPU's own thread may run the process.
            cpu.SetStopMode(StopMode.NONE);

            if (cpu.RunThreadActive)
                cpu.WakeRunThread();

            return true;
        }
    }
}
