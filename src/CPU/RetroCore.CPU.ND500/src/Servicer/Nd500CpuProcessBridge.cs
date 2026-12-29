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
    /// <summary>
    /// The M1 bridge: ties ONE CpuND500 to ONE Nd500MicrocodeServicer so that
    /// real code can be downloaded AND run (phase R1/M1 of the integration
    /// architecture). It plays the microcode's role at both seams:
    ///
    ///   servicer -> CPU (INd500ProcessHost): a start-class MICFU loads the
    ///   process context from the 21B (3WREG) register image the servicer
    ///   stashed (the LOAD-SWAPPER chain is 21B regs -> 23B 3START, catalog
    ///   7c/7d) and arms/wakes the CPU. The activation message stays WAITING -
    ///   the microcode's CNTXTLOAD -> EXECUTE, answer at the next stop.
    ///
    ///   CPU -> servicer (IMonitorCallSink): a segment-31 CALLG (MON call)
    ///   reads the parameter VALUES from CPU virtual memory (the microcode's
    ///   inline arg copy [V pseudocode 3.8]) and answers the process's own
    ///   activation message with the MOCALL stop record - real SINTRAN on the
    ///   ND-100 then services the call; the emulated MON layer is disabled
    ///   outright while this bridge is attached (mode policy 2026-07-17).
    ///
    /// THREADING (architecture §3.2): both callbacks run on the CPU's thread -
    /// OnStartProcess synchronously from the servicer's ProcessMessage (which
    /// the CPU thread drives via the doorbell/park hooks), OnMonitorCall
    /// synchronously from the instruction stream. In non-threaded deterministic
    /// mode (tests), the caller drives RunUntilStop itself after activation.
    /// One bridge per CPU instance; up to 4 such pairs per machine.
    /// </summary>
    public sealed class Nd500CpuProcessBridge : INd500ProcessHost, IMonitorCallSink, ITrapSink
    {
        private readonly CpuND500 cpu;
        private readonly Nd500MicrocodeServicer servicer;

        // D4 swapper-mapping: install the swapper's PSEG/DSEG MMU mapping exactly once, on the
        // first ND500 23B 3START. SINTRAN's 21B image sets P but carries no segment descriptor,
        // so without this the CPU fetches unmapped memory (executes 0x55 garbage and traps).
        // The mapping is built from SINTRAN's own page tables (see DeriveSwapperRegions) and is
        // reused for the domain swap-in.
        private bool _swapperMapped = false;

        // Set once the capability tables have been snapshotted at a page fault, so the
        // dump costs one line per run instead of one per repeated fault.
        private bool _capsDumpedAtFirstFault = false;

        // Set once the swap-fifo header scan has run, so it costs one line per run.
        private bool _fifoScanned = false;



        /// <summary>
        /// Wires both directions: servicer.ProcessHost and cpu.MonitorCallSink.
        /// Attaching the sink is what disables the emulated SINTRAN MON layer.
        /// </summary>
        public Nd500CpuProcessBridge(CpuND500 cpu, Nd500MicrocodeServicer servicer)
        {
            this.cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));
            this.servicer = servicer ?? throw new ArgumentNullException(nameof(servicer));
            servicer.ProcessHost = this;
            cpu.MonitorCallSink = this;
            cpu.TrapSink = this;
            cpu.MessageLock = servicer.MessageLock;
            cpu.OnRunThreadStillParked = () =>
            {
                this.servicer.WriteCurrentProcess(-1);
                ReleaseDeferredMessages();
                if (_walkAgainAtPark)
                {
                    // A walk ended early because it had started a process; that process has
                    // now stopped, so the messages left in the queue are served.
                    _walkAgainAtPark = false;
                    this.servicer.RequestQueueWalk();
                }
            };
            cpu.OnPreempt = PreemptLoadedProcess;

            // RIOM source addresses arriving over the 3022 are treated as ABSOLUTE ND-100 physical
            // word addresses, so the bridge adds no offset. The default `_private` is 0x40000, which
            // would relocate every transfer.
            // Basis: SINTRAN answers the swapper's MON 377B with source pointer 0x00210718, and
            // 0x210718 * 2 = 0x420E30 - the message buffer named in the 3022 MSGHDR link field.
            // CAVEAT [OPEN, 2026-07-20]: that agreement is weaker than it looks. ADRZERO is the
            // ND-100's VIEW of the shared window, so an ND-100 physical address inside 5MPM says
            // nothing about the ND-500 logical mapping - the two numbers are in different address
            // spaces and the match may be coincidence. Nothing in the carve tree establishes whether
            // the swapper's message buffer is private or shared memory (the one doc claiming
            // "private" derives it from the RIOM manual text, i.e. circularly). Treat this as an
            // emulator CONVENTION, not a derived fact; it has also never been observably confirmed,
            // because the source reads zero either way in the runs so far.
            // RESOLVED 2026-07-29 - the CAVEAT above is settled, and the answer is that the
            // convention is TRANSPORT-SPECIFIC, so it must not be a constant here at all.
            //
            // SINTRAN produces every ND-100-side pointer it hands the ND-500 (mailbox LINK,
            // X5BEX, the swapper's HSWPI, and RIOM's <ND-100 addr>) through the SAME converter,
            // CNVWADR. What that converter emits differs by interface:
            //   - ND500 3022 : a 24-bit ND-100 physical WORD address   -> 2 bytes per unit
            //   - octobus/5MPM : a BYTE offset inside the 5MPM window    -> 1 byte per unit
            //
            // The servicer ALREADY encodes exactly this rule for the RESIRD/RESIWR block copies
            // (ResolvePhysicalCopyAddress). Deriving base and scale from that function rather
            // than restating the rule keeps one source of truth: the copy engine and the CPU's
            // RIOM cannot drift apart, and a future third transport only has to be taught once.
            //
            // Only the SCALE comes from that function. The BASE is 0 in both cases, and the
            // difference is a genuine address-space distinction, not an oversight:
            //   - ResolvePhysicalCopyAddress is consumed by the SERVICER, which reads ND-100
            //     memory through IServicerHost, so it needs the emulator byte address of the
            //     window (Nd500AddressBase).
            //   - the CPU reads through its OWN physical path, where "ND-500 address 0 = the MPM
            //     window start" (RouteToMpm). A window-relative offset is ALREADY an ND-500
            //     physical address there, so adding the window base again would overshoot by
            //     4 MB into unbacked local memory - which is exactly the zeros we measured.
            // So: scale is derived (1 octobus / 2 ND500), base is 0.
            uint mapScale = servicer.ResolvePhysicalCopyAddress(1) - servicer.ResolvePhysicalCopyAddress(0);
            // ...and the BASE is derived from the same resolver rather than assumed to be 0.
            //
            // CORRECTION 2026-08-23 (measured). The paragraph above concluded "base is 0 in
            // both cases". That is right for the octobus, where ResolvePhysicalCopyAddress is
            // `Nd500AddressBase + addr` and the raw operand is ALREADY a window-relative byte
            // offset - adding the base again would indeed overshoot. It is WRONG for the
            // ND500 3022, where the resolver is `addr << 1` and the result is an ABSOLUTE
            // ND-100 byte address. The CPU reads through RouteToMpm, where ND-500 address 0 is
            // the window START, so for ND500 the window base has to come OFF, not stay on.
            //
            // Left at 0, the swapper's single RIOM mapped source 0x00210718 to 0x00420E30 -
            // 4 MB into an 8 MB window, backed but never written - so it transferred zeros and
            // SINTRAN printed "Fatal error from Swapper". Correct target: 0x00000E30.
            //
            // One formula covers both transports, so no generation test is needed here:
            //     windowBase = Nd500AddressBase - Resolve(0)
            //   ND500 : 0x420000 - 0        = 0x420000  (subtract the window base)
            //   octobus : 0x420000 - 0x420000 = 0         (subtract nothing - unchanged)
            // Deriving it keeps the copy engine and the CPU's own path from drifting apart,
            // exactly as the scale above already does.
            int mapWindowBase = (int)servicer.Host.Nd500AddressBase - (int)servicer.ResolvePhysicalCopyAddress(0);
            cpu.SetND100AddressMapping(0, mapScale, mapWindowBase);
        }

        /// <summary>
        /// Detach both seams (the servicer falls back to the pre-CPU
        /// immediate-answer placeholder; the CPU falls back to the emulated
        /// MON layer where compiled in).
        /// </summary>
        public void Detach()
        {
            if (ReferenceEquals(servicer.ProcessHost, this))
                servicer.ProcessHost = null;
            if (ReferenceEquals(cpu.MonitorCallSink, this))
                cpu.MonitorCallSink = null;
            if (ReferenceEquals(cpu.TrapSink, this))
                cpu.TrapSink = null;
        }

        /// <summary>
        /// The host call stack, trimmed to the frames that name the CPU / servicer path which
        /// translated an address on a parked CPU. Diagnostic only; built once per such trap.
        /// </summary>
        private static string ParkedFaultStack()
        {
            string[] lines = Environment.StackTrace.Split('\n');
            var sb = new System.Text.StringBuilder();
            int kept = 0;
            for (int i = 0; i < lines.Length && kept < 14; i++)
            {
                string l = lines[i].Trim();
                // Skip the frames of this helper and the log-line builder itself.
                if (l.Contains("ParkedFaultStack") || l.Contains("Environment.get_StackTrace") || l.Length == 0)
                    continue;
                int at = l.IndexOf(" in ", StringComparison.Ordinal);
                if (at > 0) l = l.Substring(0, at);   // drop file:line, keep the method
                sb.Append(kept == 0 ? "" : " <- ").Append(l.Replace("at ", ""));
                kept++;
            }
            return sb.ToString();
        }

        /// <summary>
        /// T1: unhandled (no local THA handler) non-ignorable/fatal trap - write
        /// and answer the trap stop record (STOPR=2, TRAPN, saved P). True parks
        /// the CPU (the caller sets WAIT) until a 25B 3TRACO continues it; false
        /// (no active process message) keeps the legacy CPUException halt.
        /// </summary>
        public bool OnUnhandledTrap(ushort trapNumber, uint trappingPc, uint trapAddress)
        {
            servicer.WriteCurrentProcess(-1);   // off the CPU before SINTRAN is told

            // The park state AT ENTRY, before anything here (the context save, the answer) has
            // touched it. `before` further down is read after the save and shows WAIT for every
            // genuine instruction fault too, so it cannot say whether the CPU was already parked
            // when the fault was raised. This can.
            StopMode atEntry = cpu.StopMode;
            // Build the hardware-order MMS status word for the trap record
            // (CARVE-ANSWER-TRAP-RECORD-OFFSETS-AND-MMS-BITS-2026-08-11):
            // STATE bits 31-29 = 100 read / 101 write (read-vs-write is NOT a
            // single WR bit); the low byte is the MMWHERE sub-code + MMINST
            // (bit 6 = PROGRAM) exactly as the MMU latched it - the same
            // encoding the hardware's MMS delivers (NDIX's cx_info word).
            // A non-MMU trap has no latch: mms/psn stay 0 = "not collected".
            uint mms = 0;
            ushort psn = 0;
            if (cpu.MmuFaultWhere != 0)
            {
                mms = (cpu.MmuFaultIsWrite ? 0xA0000000u : 0x80000000u) | cpu.MmuFaultWhere;
                psn = cpu.MmuFaultPsn;
            }
            // PAGE-IN COUPLING (HOOK 2): register the PTE this process is parking on, BEFORE
            // SaveLoadedProcessContextOnStop below - that saves the context via a translating write
            // which can overwrite the MMU's LastPageFaultPteAddress latch. No-op unless the coupling
            // env var is set and the latch holds a real PS_ASI not-present address.
            RegisterPageinWait();
            // Record the CPU's park state around the answer. The domain's first fetch page-faults
            // (correct - demand paging), we report it, and then a SECOND identical fault arrives
            // with NO SINTRAN message between the two. The run loop honours StopMode.WAIT, so
            // something clears it; this says whether it was already gone when the sink ran.
            // MonCallLog rather than Logger.Log - the CPU-level log is filtered out of the test
            // output, so the first version of this diagnostic was written where nobody could
            // read it.
            // The process is parking on this trap - freeze its registers into its own block, with
            // P set to the RESTART address. A page fault (46B) and a protect violation (44B) both
            // mean "this instruction did not complete", so both must resume ON it, not after it.
            //
            // EXCEPT A FAULT RAISED BY THE 26B ANSWER COPY. No instruction is executing then: the
            // copy is the microcode's MSG_CONWR_1 loop, run after the MON-call stop, and P already
            // holds the restart address (P := L at CALL_MON9 004012, past the CALLG). P1 still
            // names the CALLG, so restarting there would make the program issue the monitor call
            // a second time. The record carries P, which is also what the microcode's fault
            // collector writes outside a call (011075B/011076B: DP := P).
            bool raisedByAnswerCopy = _answerCopyInProgress;
            if (raisedByAnswerCopy)
            {
                _answerCopyTrapped = true;
                trappingPc = cpu.regs.PC;
            }
            SaveLoadedProcessContextOnStop("trap stop", retryFaultingInstruction: !raisedByAnswerCopy);

            // ...AND SET THE LIVE P, not just the saved copy.
            //
            // Saving the restart address into the context block is NOT enough, because a restart
            // for the SAME process never reads that block back. The microcode's context switch at
            // 011473B compares the loaded process against the wanted one and, when they match,
            // "if same -> POPRET  save AND load both skipped" - so a 3MONCO/trap restart naming the
            // running process resumes from the LIVE registers. On real hardware P must therefore
            // already hold the restart address at the moment of the park.
            //
            // MEASURED 2026-08-24 from the ND-500 instruction trace, which showed the save was
            // right and the resume was still wrong:
            //   1542142: 0x08000004  call $0x800453A,$0   B[00000000]   <- faulted on its target
            //   1544184: 0x0800000A  w1 := $0x8000004     B[00000000]   <- resumed AFTER the call
            //   1544186: 0x08000010  w1 =: B.0xC          B[00000000]   <- and died here
            // For contrast the SWAPPER's entry at the same address is an INIT, which builds its
            // own frame in one instruction (B[00000000] -> B[08024254]) and so never depended on a
            // CALL surviving a page fault. That is why this defect only ever showed on a domain.
            //
            // Guarded on P1 != 0: a trap that never latched P1 must not restart the process at 0.
            // DIAGNOSTIC SWITCH: set ND500_NO_RESTART_P1=1 to skip this and resume at regs.PC the
            // way the emulator did before 2026-08-24. It exists so this change can be RULED OUT as
            // the cause of a symptom rather than argued about - the LED-FORTRAN run shows the
            // swapper's INIT faulting one byte at a time, and "my fix caused that" and "my fix is
            // innocent" look identical from a single run. Default (unset) is the fix ON.
            bool restartAtP1 = Environment.GetEnvironmentVariable("ND500_NO_RESTART_P1") != "1";
            if (restartAtP1 && !raisedByAnswerCopy && cpu.Registers.P1 != 0 && cpu.regs.PC != cpu.Registers.P1)
            {
                NoteMonCall($"  RESTART-P: PC 0x{cpu.regs.PC:X8} -> P1 0x{cpu.Registers.P1:X8} "
                    + "(retryable fault: re-execute the faulting instruction)");
                cpu.regs.PC = cpu.Registers.P1;
            }

            StopMode before = cpu.StopMode;
            // SNAPSHOT THE FAULT RECORD BEFORE THE ANSWER. AnswerTrapStop writes the trap
            // record through WriteVirtualMemory, and that write TRANSLATES - so it can raise
            // (or, on the inspection path, merely record) a page fault of its own and
            // overwrite LastPageFault. Reading it afterwards made this diagnostic describe a
            // fault caused by the very call it was reporting on: the line printed
            // "addr=0x08000004 ... | MMU page fault at 0x080240B4", two different addresses in
            // one record, and the mismatch was manufactured here rather than observed.
            string faultBefore = cpu.LastPageFault ?? "(no page-fault record)";
            bool took = servicer.AnswerTrapStop(trapNumber, trappingPc, trapAddress, mms, psn);
            string faultAfter = cpu.LastPageFault ?? "(no page-fault record)";
            {
                // LOG THE FAULTING ADDRESS, not just the PC. trapAddress was passed straight
                // into AnswerTrapStop and never printed, so three traps in a row all read
                // "pc=0x08000004" and looked like the same fault repeating - when the PC is
                // simply stale for a fault raised outside instruction execution (the restart
                // write-back path raises one from inside the servicer). The address is what
                // distinguishes them, and the CPU's own reason string says which check refused.
                NoteMonCall(
                    $"  TRAP {System.Convert.ToString(trapNumber, 8)}B pc=0x{trappingPc:X8} "
                    + $"addr=0x{trapAddress:X8} mms=0x{mms:X4} psn={psn} "
                    // WHICH fault does this record describe? Identical reason text on two
                    // traps cannot say, and LastPageFault is never cleared between them.
                    + $"faultSeq={cpu.MmuFaultSeqForDiagnostics} "
                    + $"stopMode before={before} after={cpu.StopMode} took={took}"
                    // WHO RAISED A FAULT ON A PARKED CPU. A trap that arrives with WAIT already set
                    // was not raised by the run loop starting an instruction - it came from a path
                    // that kept translating after the park (the tail of the parking instruction, a
                    // servicer copy, a write-back). MEASURED 2026-09-26 (LED-FORTRAN-A01, B25): 15
                    // read PVs on segment-0 0x04..0x3C right after MON 0B, all with before=WAIT and
                    // P1 still the MON-call instruction - no message in between, so the PC alone
                    // could not name the caller. The host stack can.
                    // MEASURED 2026-09-26 (b25-run2): the stack named the HARNESS - the test's
                    // trap-handler probe read the STU handler's bytes through ReadVirtualMemory32
                    // after MON 0B, vector[28] had read as 0, and the 16 reads at 0x00..0x3C were
                    // each delivered to SINTRAN as a 44B. The probe now reads for inspection.
                    + (atEntry != StopMode.NONE ? $" | RAISED-WHILE-PARKED(stopMode at entry={atEntry}) stack: {ParkedFaultStack()}" : "")
                    // BOTH RECORDS, ALWAYS, EACH LABELLED. This used to print LastPageFault only -
                    // but a PROTECT VIOLATION (trap 44B) records itself in LastProtectionViolation,
                    // so for those traps the line showed a stale PAGE-FAULT record from an earlier,
                    // unrelated fault. MEASURED 2026-08-24: the 44B at pc=0x08000010 printed a
                    // "BEFORE:" describing the page fault at 0x0800453A - a different address, a
                    // different trap, and an operand dump belonging to neither. It read as evidence
                    // about the protect violation and was not.
                    // Selecting the "right" record by trap number would just move the guess; print
                    // both and let the reader see which one is current.
                    // THE CPU'S OWN REASON FOR THIS TRAP, in its own words. A page fault has
                    // PAGEFAULT-REC and a protect violation has PROTECT-REC, but every OTHER
                    // trap - 43B instruction sequence error above all - had no record at all
                    // and printed as a bare number plus a PC. Dozens of instruction handlers
                    // raise 43B; the PC alone cannot say which rule was broken.
                    + $" | TRAP-REASON: {cpu.LastTrapReason}"
                    + $" | {DumpCodeAt(trappingPc)}"
                    + $" | PAGEFAULT-REC: {faultBefore}"
                    + $" | PROTECT-REC: {cpu.LastProtectionViolation ?? "(none)"}"
                    // The registers AT THE TRAP. A zero-capability fault on logical segment 0
                    // (MM_ZEROCAP) means some base register held ~0 where a segment-1 pointer
                    // belonged; without these there is no way to say WHICH, and the operand text
                    // above cannot answer it because it belongs to whichever fault last recorded.
                    + $" | REGS B=0x{cpu.regs.B:X8} R=0x{cpu.regs.R:X8} L=0x{cpu.regs.L:X8}"
                    + $" TOS=0x{cpu.Registers.TOS:X8} I1=0x{cpu.regs.I1:X8} I2=0x{cpu.regs.I2:X8}"
                    + $" I3=0x{cpu.regs.I3:X8} I4=0x{cpu.regs.I4:X8}"
                    // THE LOCALS AT B, AS THE FAULT SAW THEM. Added 2026-09-18 for LINKER-B01 (T1.8):
                    // its clear-loop at 0xB00242E5 keeps ptr in b.0x1C and the loop END in b.0x20,
                    // and read one word past a 2 KB block. Whether END was past the block (the read
                    // is legal and the page should exist) or not (the >= exit test failed) is a
                    // question about b.0x20, which no register holds. Read without faulting
                    // (TryReadInspect); '?' = not mapped.
                    + LocalsAtB(cpu.regs.B)
                    + (faultAfter == faultBefore ? "" : $" | AFTER(answer caused this): {faultAfter}")
                    // THE CAPABILITY TABLE AS IT WAS AT THE FAULT, not at a stage boundary.
                    // MEASURED 2026-08-25 (LED-FORTRAN-A01): the fault record said data
                    // segment 1 had cap=0xC00C -> psn=12 with PST[12] zero, while the
                    // end-of-run dump of the SAME segment said cap=0x8001 -> psn=1. Two
                    // different answers for one segment, and the later dump cannot say what
                    // the fault saw - the domain can be switched out by the time it runs.
                    // The swapper's complaint is specifically "illegal physical segment
                    // NUMBER" (ND-05.017.01 App. A, 22B PAGE_FAULT), so whether psn=12 is a
                    // real table entry or a misread is the whole question, and only a
                    // snapshot taken here can answer it.
                    // Once per run: the table is small (zero entries are skipped) but the
                    // fault repeats, and a per-fault dump would bury the run log.
                    + (_capsDumpedAtFirstFault ? "" : DumpCapsOnce(cpu)));
            }
            return took;
        }

        /// <summary>
        /// Start-class MICFU (23B 3START / 25B 3TRACO): load the stashed 21B
        /// register image and arm the CPU. Returns false (= decline, servicer
        /// answers immediately exactly like pre-CPU) when no register image has
        /// been stashed - nothing is runnable without a context, and declining
        /// keeps every existing no-CPU flow byte-identical.
        /// </summary>
        public bool OnStartProcess(uint msgByteAddress, ushort micfu)
        {
            // PAGE-IN COUPLING (HOOK 3): a 3TRACO resume of a process parked on a PS_ASI page the
            // guest swapper has not populated yet is HELD PARKED (answered, not run) instead of
            // resumed into an immediate re-fault that churns SINTRAN into NO SUCH PAGE. The wait is
            // cleared by RecheckPageinWaits once the swapper's late batch populates the PTE, so a
            // later resume proceeds. No-op unless the coupling env var is set and this exact process
            // is registered waiting (PageinGateHoldsResume returns false otherwise).
            if (micfu == (ushort)N5MicroFunction.TrapContinue && (cpu.StopMode & StopMode.WAIT) != 0
                && PageinGateHoldsResume(servicer.Messages.ReadMessageX5Cpu(msgByteAddress)))
            {
                return true;   // answered; the process stays parked until its PTE is present
            }

            // R2-6 (bus R2 review): 25B 3TRACO on a WAIT-parked process is a
            // RESUME, not a fresh start - reloading the 21B image here would
            // reset P to the swapper ENTRY POINT after every trap stop (the
            // swapper would restart from scratch after its first page-fault
            // fix). The live register state was never unloaded; just un-park.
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

            // THE PROCESS STATE COMES FROM THE CONTEXT BLOCK (2026-08-24, measured).
            //
            // SINTRAN fills the context block DIRECTLY with MICFU 14B physical copies - the
            // mechanism model records 14B used 44 times per boot for "swapper delivery + START",
            // and ResiwrLog.Count is 44 in every run - so by the time 3START arrives the block
            // already holds the complete state, P included. Dumped from the MICROWORD lane, which
            // succeeds at place-and-run, the block at phys 0x25100 reads:
            //
            //   0x25100: 08000004 08008245 08024278 08024300   reg0=P reg1=L reg2=B reg3=R
            //   0x25140: 00000002 00000000 48480003 08026198   reg16=ST1 reg18=PS reg19=TOS
            //   0x25200: 08000004                              the NEXT process, same shape
            //
            // reg0 P = 0x08000004 - the FULL virtual address, segment bits and all. There is no
            // missing segment, and nothing to take from a carve: the block has it, for EVERY
            // process. The 21B register image is a smaller, separate thing that carries P as an
            // offset only, which is why deriving the start state from it needed a segment patched
            // in afterwards - and that patch was a swapper-specific constant in a shared path.
            //
            // StartProcessFromContextBlock already exists and the Samson path already uses it;
            // the ND500 path was the odd one out. Same helper, same behaviour, every program.
            // DECLARE THE DIT BASE BEFORE STARTING, IF THE MAILBOX TAUGHT US ONE.
            //
            // [standoff sections 160/161] StartProcessFromContextBlock fills a zero THA from the
            // DIT, but only `if (regs.THA == 0 && regs.DitConfigured)` - and on the octobus lane
            // nothing ever set DitConfigured, so that load could never run and THA stayed 0 with
            // the fix in the binary. The base is not knowable at attach time (PHYSRD/PHYSWR are
            // segment-relative), but it IS knowable once a write into the trap-config block has
            // been resolved, which the servicer now records as ObservedDitBase.
            //
            // The order this depends on is MEASURED, not assumed: cache-clear, thirteen PHYSWR,
            // THEN 3START. All twelve fields are in memory before the process starts.
            //
            // DeclareDitBase, NEVER SetupDIT - SetupDIT zeroes every 256-byte PCB after setting
            // the base, which would erase the twelve fields SINTRAN had just written and
            // reproduce THA=0 exactly, reading as "the fix did nothing" rather than as a new bug.
            // That hazard is pinned by
            // TestND500_DitBaseZeroIsAValidBase.DeclaringTheBase_DoesNotEraseATableTheGuestWrote.
            //
            // Only when the CPU has no base of its own: a lane that already configured one (the
            // classic 3022 path does) keeps it, so this cannot disturb the other generation.
            // GUARD ON THE WRITE COUNT, NOT ON THE BASE VALUE.
            //
            // On the octobus lane the correct base is ZERO - the copy path addresses ND-500
            // physical memory directly, so the trap-config block really does live at 0x96..0xC7
            // of physical 0. Testing `ObservedDitBase != 0` would therefore skip in exactly the
            // case it is meant to serve, and "no base learned" and "the base is 0" are the same
            // value. The write COUNT distinguishes them, which is why it exists.
            if (servicer.ObservedDitWrites > 0 && !cpu.Registers.DitConfigured)
            {
                cpu.DeclareDitBase(servicer.ObservedDitBase);
                NoteMonCall($"  DIT BASE learned from {servicer.ObservedDitWrites} trap-config "
                            + $"write(s): 0x{servicer.ObservedDitBase:X8}");
            }

            if (servicer.LastStartContextAddress != 0
                && cpu.StartProcessFromContextBlock(servicer.LastStartContextAddress, run: false))
            {
                // PS IS THE ONE THAT DECIDES WHETHER TRANSLATION CAN WORK, so record it with the
                // source. MEASURED 2026-08-24 across seven CPU-STAT runs on the real-SINTRAN path:
                // a context-block start gives PS=3, whose process segment (PST[3]=0x00DE -> phys
                // 0x6F000) carries a coherent capability table - segment 1 resolves to PSN 2
                // (program) and PSN 1 (data), and PST[1]/PST[2] are exactly the swapper's page
                // tables at 0x6E000/0x6E800. A register-image start gives PS=10, whose segment
                // (PST[10]=0x01AC -> phys 0xD6000) names PSN 11/12 - and those PST entries do not
                // exist, which is the "PST entry 11 is ZERO" page fault.
                // So the two start paths do NOT agree about PS, and only one of them can be right.
                LastStartSourceReport =
                    $"context block @0x{servicer.LastStartContextAddress:X8} -> P=0x{cpu.regs.PC:X8} " +
                    $"PS={cpu.Registers.PS} CED={cpu.Registers.CED} CAD={cpu.Registers.CAD}";
            }
            else
            {
                // Fallback: no usable context block (StartProcessFromContextBlock returns false
                // when P reads zero, i.e. SINTRAN has not filled it). Use the 21B image, which
                // shares ApplyRegisterBlockValue with every other register path so the two can
                // never disagree about what "register n" means.
                ushort[] image = servicer.ProcessZeroRegisterImage;
                if (image == null)
                    return false;

                ushort firstReg = servicer.ProcessZeroFirstRegister ?? 0;
                if (!cpu.StartProcessFromRegisterImage(firstReg, image, run: false))
                    return false;

                // Print the RAW reg-18 halfwords this PS was decoded from, not just the result.
                // The existing carve note says "reg18 = 0x48480003 -> PS 3" (masked to 13 bits),
                // but the live register-image starts are producing PS=10, so either this image
                // carries a different reg 18 or the decode is wrong - and the derived value alone
                // cannot tell those apart. firstReg + the two halfwords settle it.
                int r18 = 18 - firstReg;
                string raw = (r18 >= 0 && r18 * 2 + 1 < image.Length)
                    ? $"0x{image[r18 * 2]:X4}{image[r18 * 2 + 1]:X4}"
                    : $"(reg 18 not in this image: firstReg={firstReg}, {image.Length} halfwords)";
                LastStartSourceReport =
                    $"21B register image (no context block) -> P=0x{cpu.regs.PC:X8} " +
                    $"PS={cpu.Registers.PS} CED={cpu.Registers.CED} CAD={cpu.Registers.CAD} " +
                    $"firstReg={firstReg} raw reg18={raw}";
            }

            // FUNCTIONAL SWAPPER (D4, 2026-07-19): the swapper (process 0, started with P in
            // SEGMENT 0 = the low logical entry 0x04) is 128-bit control-store MICROCODE on this
            // ND-5800 image - it has NO macro-code image (VERIFIED: the 14B swapper image is page
            // tables + zero data), so running the functional CpuND500 just fetches zeros and traps
            // illegal-instruction. Emulate its EFFECT instead: announce it alive via its MON 377B
            // (N5SWAP, arg VALUE=1) self-announce, which SINTRAN's SWPDECODER turns into
            // "swapper free" (catalog 7d). The real work (running an actual DOMAIN, which IS
            // macro-code in a higher segment) still goes to the CPU below.
            // Map the started process's image into the MMU from SINTRAN's OWN page tables, then run
            // the real code on the CPU. The swapper IS ordinary ND-500 executable code in its own
            // segment (NOT microcode - microcode is what "> Loading Control Store" puts in the CPU's
            // control storage); SINTRAN has already placed it in the MPM window, so there is nothing
            // to fake and nothing to inject - we only have to map it and let the interpreter run.
            // Point the MMU at SINTRAN's OWN segment table BEFORE the shadow
            // mapping, so the guest walk is what translates when it can. The
            // shadow map stays as the fallback for the case where the control
            // store carries no patched base (see InstallGuestSegmentTable).
            InstallGuestSegmentTable(servicer.LastStartContextAddress);

            if (!_swapperMapped && servicer.ResiwrLog.Count > 0)
            {
                InstallSwapperMapping();
                _swapperMapped = true;
            }

            // The CPU now holds THIS process's registers - the microcode's AM#10 := AM#22
            // (011500B). A later restart naming another process needs to know whose context to
            // save, and without this it would have nothing to save from.
            NoteLoadedProcess(servicer.LastStartX5Cpu);
            NoteExecuting();
            // Say so, so "the start path ran" and "the bridge knows a process is loaded" stop
            // being the same assumption. Standoff 256: the run reports startSeen=1 and
            // startTaken=True while the bridge still held _loadedX5Cpu=-1 at the first MON call.
            NoteMonCall($"  PROCESS START recorded: _loadedX5Cpu := {servicer.LastStartX5Cpu}");

            // The process becomes active: a trap already pending and enabled in the status it
            // was started with is taken before its first instruction. Armed here, after every
            // register of the started process is in place. See
            // CpuND500.TakePendingTrapAtActivation.
            cpu.ArmActivationTrapCheck();

            // The last step: from here on the CPU's own thread may run the process.
            cpu.SetStopMode(StopMode.NONE);

            // Threaded mode: ring the doorbell so the parked run thread starts
            // executing. Non-threaded (deterministic test) mode: RunThreadActive
            // is false and the caller drives RunUntilStop itself.
            if (cpu.RunThreadActive)
                cpu.WakeRunThread();

            return true;
        }

        /// <summary>
        /// Derive the just-started swapper's PSEG/DSEG physical extents by READING THE PAGE TABLES
        /// SINTRAN ITSELF BUILT, rather than guessing from the 14B RESIWR transfer extents.
        /// <para>
        /// Why: the earlier extent-based derivation (largest contiguous RESIWR run = PSEG) mis-mapped
        /// the swapper. Live D4 capture 2026-07-19 showed the 44 RESIWR transfers cover
        /// 0x5A000-0x6F7FF and are 40/44 pages ZERO - that is the DSEG plus the tables, NOT the code.
        /// The executable swapper sits at 0x06F800 (19 dense pages, byte-for-byte identical to
        /// SWAPPER-K01.PSEG, 38161 bytes) and was delivered by the separate "> Loading Swapper" path,
        /// so no RESIWR ever names it. But SINTRAN hands us the answer: the RESIWR page at 0x6E800
        /// holds the PROGRAM page table (PFNs 0x00DF, 0x00E0, ... and 0xDF &lt;&lt; 11 = 0x06F800) and
        /// the page at 0x6E000 holds the DATA page table (PFNs 0x0049 ... = 0x24800). So find the
        /// ascending-PFN tables and follow them.
        /// </para>
        /// No LINQ / no foreach (project rule); n is small (~44 transfers).
        /// </summary>
        /// <param name="progBase">Physical byte base of the swapper program segment (PSEG).</param>
        /// <param name="progLen">Byte length of the PSEG (pages named by its page table).</param>
        /// <param name="dataBase">Physical byte base of the swapper data segment (DSEG).</param>
        /// <param name="dataLen">Byte length of the DSEG.</param>
        /// <returns><c>true</c> when both page tables were located and classified.</returns>
        private bool DeriveSwapperRegions(out uint progBase, out uint progLen, out uint dataBase, out uint dataLen)
        {
            progBase = 0; progLen = 0; dataBase = 0; dataLen = 0;
            var log = servicer.ResiwrLog;
            int n = log.Count;
            if (n == 0) return false;

            // Walk every RESIWR page looking for a PFN TABLE: 16-bit big-endian words forming a
            // strictly ascending run w[i+1] == w[i]+1 starting at a non-zero PFN. Observed live
            // (D4 capture 2026-07-19): dest 0x6E000 = 0049 004A 004B ... and dest 0x6E800 =
            // 00DF 00E0 00E1 ... - SINTRAN builds exactly two such tables, one per segment.
            uint[] tblBase = new uint[2];    // physical byte base = pfn0 << PGSHIFT
            uint[] tblLen = new uint[2];     // pages in the ascending run << PGSHIFT
            int tblCount = 0;
            for (int i = 0; i < n && tblCount < 2; i++)
            {
                uint dest = log[i].destNd500;
                uint words = log[i].nrbyt / 2;
                if (words < 3) continue;
                uint w0 = (uint)((cpu.ReadMpmByte(dest) << 8) | cpu.ReadMpmByte(dest + 1));
                if (w0 == 0) continue;
                uint pages = 1;
                while (pages < words)
                {
                    uint off = pages * 2;
                    uint w = (uint)((cpu.ReadMpmByte(dest + off) << 8) | cpu.ReadMpmByte(dest + off + 1));
                    if (w != w0 + pages) break;
                    pages++;
                }
                if (pages < 3) continue;    // 3+ consecutive PFNs = a table, not coincidence
                tblBase[tblCount] = w0 << PgShift;
                tblLen[tblCount] = pages << PgShift;
                tblCount++;
            }
            if (tblCount != 2) return false;

            // Classify the two tables. The DATA (DSEG) table points INTO the RESIWR-written area
            // (SINTRAN DMAs the zero-initialised data pages itself); the PROGRAM (PSEG) table points
            // at memory NO RESIWR ever wrote - the swapper's executable code arrives by the separate
            // "> Loading Swapper" path, which is precisely why deriving the code base from RESIWR
            // extents produced the zero-filled DSEG instead (D4 mis-map, corrected 2026-07-19).
            int progIdx = -1, dataIdx = -1;
            for (int t = 0; t < 2; t++)
            {
                bool covered = false;
                for (int i = 0; i < n && !covered; i++)
                {
                    uint s = log[i].destNd500;
                    if (tblBase[t] >= s && tblBase[t] < s + log[i].nrbyt) covered = true;
                }
                if (covered) dataIdx = t; else progIdx = t;
            }
            if (progIdx < 0 || dataIdx < 0) return false;

            progBase = tblBase[progIdx]; progLen = tblLen[progIdx];
            dataBase = tblBase[dataIdx]; dataLen = tblLen[dataIdx];
            return true;
        }

        /// <summary>ND-500 page shift (2 KB pages) - mirrors CpuND500.PGSHIFT.</summary>
        private const int PgShift = 11;

        /// <summary>
        /// Install the just-started swapper's PSEG/DSEG MMU mapping (I/D split: fetch-only program
        /// capability + writable data capability; segment = P's top 5 bits, domain = CAD). The
        /// extents come from SINTRAN's own page tables, so the code the CPU fetches is the code
        /// SINTRAN actually placed - nothing is injected or overwritten.
        /// </summary>
        /// <summary>
        /// Point the CPU's MMU at the GUEST's own Physical Segment Table, so
        /// translation walks SINTRAN's real tables instead of falling back to
        /// the emulator's shadow capabilities.
        /// <para>WHY THIS WAS MISSING AND WHAT IT BROKE (measured 2026-08-23):
        /// nothing outside the MMU unit tests had ever set <c>PSTP</c>, so
        /// <c>TryReadGuestCapability</c>'s <c>if (PSTP == 0 || regs.PS == 0)</c>
        /// guard always failed and every access used the shadow map. That map
        /// covers segment 1 only, so a SEGMENT 0 access fell through to identity:
        /// the swapper read logical 0x18 as PHYSICAL 0x18, got the uninitialised
        /// MPM fill 0x55555555, and SINTRAN printed
        /// <c>Fatal error from Swapper, ERROR CODE 200B</c>. The microword lane
        /// translates the same address to 0x000D3018.</para>
        /// <para>Both inputs come from the machine, not from constants:</para>
        /// <list type="bullet">
        /// <item>PSTP - the SINTRAN-patched control store, see
        /// <see cref="IServicerHost.TryGetPhysicalSegmentTableBase"/>.</item>
        /// <item>PS - the per-process context block at <c>+0x48</c>, whose low
        /// halfword is the process-segment index. MEASURED: the two live
        /// processes carry AL#17 = 0x4C48000A and 0x48480003, giving PS 10 and 3,
        /// and PST entries 10 and 3 hold pages 0x16C and 0x0DE - exactly the
        /// capability-table bases (0xB6000 / 0x6F000) those processes use.</item>
        /// </list>
        /// <para>The ND500 PST is HALFWORD-indexed; see
        /// <c>CpuND500.Nd500HalfwordTables</c> for that measurement.</para>
        /// </summary>
        private void InstallGuestSegmentTable(uint contextBlockByteAddress)
        {
            if (!servicer.Host.TryGetPhysicalSegmentTableBase(out uint pstBase))
            {
                LastGuestPstReport = "no PST base available (control store not loaded, or word 007771B unpatched)";
                return;
            }

            // The servicer only knows the context address once SINTRAN has told
            // it where the register block is; until then it is 0 and reading
            // "0x48" would land on raw MPM. MEASURED before this guard existed:
            // ctx=0x000000 gave AL#17 = 0x55555555 (the MPM fill) and installed
            // PS = 21845 - nonsense that the old `ps == 0` check waved through.
            // PS is NOT read from the context block: SINTRAN delivers it in the
            // 21B START REGISTER IMAGE as reg 18, and StartProcessFromRegisterImage
            // has already loaded it (masked to 13 bits - see the case 18 comment).
            // MEASURED: reg18 = 0x48480003 -> PS 3, which is the same value the
            // microword lane carries in AL#17 while addressing PST entry 3.
            // The context block is NOT populated at first start on this lane -
            // reading 0x25100+0x48 gave 0x00000000 - so it cannot be the source.
            uint ps = cpu.Registers.PS;
            if (ps == 0 || ps >= 128)
            {
                LastGuestPstReport = $"PS={ps} from the start register image is out of range, guest walk NOT enabled";
                return;
            }

            // THE MMU READS ITS OWN FIELD, NOT Registers.PSTP. There are two
            // PSTP storage locations and they can disagree:
            //   CpuND500.MMU.cs:364  public uint PSTP;              <- ReadPstEntry uses THIS
            //   Registers.cs:848     public uint PSTP { get; set; } <- MMUConfiguration sets this
            // MEASURED: setting Registers.PSTP left the MMU reporting
            // "capability tables for CED=0 (PS=3, PSTP=0x00000000)" and the guest
            // walk stayed off. The register-write path (CpuND500.cs case PSTP)
            // also targets the MMU field, so Registers.PSTP has no reader at all -
            // which is why MMUConfiguration.ApplyToCpu never enabled the walk
            // either, and why its 4-byte stride was never exercised.
            cpu.PSTP = pstBase;

            // TABLE WIDTH IS A CPU-TYPE PROPERTY, NOT A CONSTANT. This was hardcoded to true,
            // which is right for the ND500 and wrong for an ND-5000 - and this bridge
            // is reachable on both, so the hardcode quietly told a 5000 it had halfword tables.
            //
            // ND500: halfword PST/page-table entries (bit 15 write-protect, page in
            // bits 13-0), which is what PageTableEntryStride and ReadPageTableEntry branch on.
            // ND-5000: word-wide entries - see ND-ND5000-08 Memory Management System, whose
            // translation walk reads and rewrites a PUWPT entry per access.
            //
            // The two generations differ in more than width here. On the ND500 machine PGU
            // and WIP are HARDWARE broadside buffers reached through IWIPGU/DWIPGU with DPROCC
            // bit 7 selecting which; on the ND-5000 they live in the PUWPT table in MEMORY and
            // are updated by the walk itself (ND-ND5000-08 @1 PUWPR / @3 PUWPW,
            // "PUWPT entry := LA + PGU/WIP"). Anything implementing those must branch here too,
            // not assume one mechanism for both.
            bool nd500Tables = cpu.Generation == Nd500Generation.ND500;
            cpu.Nd500HalfwordTables = nd500Tables;

            LastGuestPstReport = $"PSTP=0x{pstBase:X8} PS={ps} (from the 21B start register image), "
                + (nd500Tables ? "halfword PST (ND-500)" : "word PST (ND-5000)");
        }

        /// <summary>What the last <see cref="InstallGuestSegmentTable"/> did, or
        /// why it did nothing.</summary>
        public string LastGuestPstReport = "(InstallGuestSegmentTable never ran)";

        private void InstallSwapperMapping()
        {
            if (!DeriveSwapperRegions(out uint progBase, out uint progLen, out uint dataBase, out uint dataLen))
            {
                LastSwapperMapReport = "DeriveSwapperRegions FAILED (no two ascending-PFN page tables found) - NO mapping installed, MMU left disabled";
                return;
            }
            // The swapper is LINKED AT SEGMENT 1 (virtual base 0x08000000) - CARVED, not inferred:
            // swapper-k01-pseg.asm disassembles at base 0x08000000 and the code's own operands are
            // segment-1 addresses. Entry `init $1000441124,$44,$17504` = 0x08024254, which the deep
            // analysis pins as the run-time stack bottom (DSEG 0x24254..0x26197, 8004 bytes), and
            // `call $1000100645` = 0x080081A5 is a PSEG-internal call. Both matched our live traps
            // exactly (write 0x08024255; fetch 0x080081A5).
            // THE SEGMENT IS DERIVED FROM THE RUNNING PROCESS, never from a constant (2026-08-24).
            // P now comes from the context block SINTRAN filled, so it already carries its segment
            // bits (measured 0x08000004) and the segment number falls straight out of it. Nothing
            // here knows which program is running.
            uint progSeg = cpu.regs.PC >> 27;
            // Code and data share logical segment 1 and are told apart by the I/D split: the PROGRAM
            // capability resolves segment 1 to the PSEG, the DATA capability resolves the same
            // segment 1 to the DSEG. Both regions come from SINTRAN's own page tables, so nothing
            // here is invented - only the segment NUMBER comes from the carve.
            uint dataSegment = progSeg;
            uint dom = cpu.regs.CAD;
            cpu.MapExistingPhysicalRegion(dom, progSeg, isProgram: true, progBase, progLen, writable: false);
            if (dataLen > 0)
                cpu.MapExistingPhysicalRegion(dom, dataSegment, isProgram: false, dataBase, dataLen, writable: true);
            // CARVE-CORRECT mapping = segment 1 only (above). LIVE D4 capture (2026-07-21) pinned the
            // per-segment blockers the swapper hits at cold-start while processing an EMPTY work
            // message (RIOM read all zeros, no work pending):
            //   1) DATA SEGMENT 0, offset 10: `laddr r2.0x0A` with r2=0 -> protection violation at
            //      PC=0x0800913B ("The Swapper stopped" -> RUN "NO WELL DEFINED PROGRAM"). Only 194
            //      instructions run.
            //   2) DATA SEGMENT 13 (VA 0x6800004C), offset ~0x4C, at PC=0x0800878B: read as system
            //      data.
            // The previously-reverted "blanket map" probe (all 32 segments -> these two tables) was
            // re-run 2026-07-21 as an experiment: it PASSES blocker 1 (swapper runs 876,990
            // instructions past 0x913B) but then reads UNINITIALIZED garbage (0x55555555) from the
            // aliased segment 13 and fatal-errors -> "system error - ND-500(0) CPU locked / Fatal
            // error from Swapper". So blanket aliasing is a confirmed DEAD END: the swapper needs each
            // segment mapped to its own CORRECT physical region, not duplicates of the DSEG. Reverted.
            // NEXT: carve what data segment 0 (offset 10) and segment 13 (offset 0x4C) must resolve to
            // for the swapper (open question Q-MMU-06 / capability set). Physical page 0 is never
            // mappable (PTE bit 0 = protection, bits 31-2 = PFN, PFN==0 = not present).
            cpu.EnableProgramMMU();
            cpu.EnableDataMMU();
            LastSwapperMapReport =
                $"mapped dom={dom} progSeg={progSeg} dataSeg={dataSegment} P=0x{cpu.regs.PC:X8} " +
                $"PSEG=0x{progBase:X8}+0x{progLen:X} DSEG=0x{dataBase:X8}+0x{dataLen:X} (program+data MMU enabled)";
        }

        /// <summary>
        /// What the last <c>InstallSwapperMapping</c> actually did (or why it did nothing).
        /// Diagnostic only - a silent "no mapping" and a correct mapping are indistinguishable from
        /// the outside, and telling them apart is exactly what the D4 bring-up needs.
        /// </summary>
        public string LastSwapperMapReport = "(InstallSwapperMapping never ran)";

        /// <summary>
        /// Where the last process start took its register state from - the context block or the
        /// 21B image - and the P it produced. A start that silently fell back to the image looks
        /// exactly like one that read the block, and telling them apart is the whole point.
        /// </summary>
        public string LastStartSourceReport = "(no process started yet)";

        /// <summary>
        /// 17B (3DEPR): deposit one register into the live register file.
        /// </summary>
        /// <param name="regNum">0-based ND-500 register-block index (0 = P).</param>
        /// <param name="value">The 32-bit value.</param>
        /// <returns>Always <c>true</c> - the CPU is present, so the value lands.</returns>
        /// <remarks>
        /// Goes through the SAME mapping as the 21B block image
        /// (CpuND500.DepositRegisterBlockValue -> ApplyRegisterBlockValue), so a single
        /// deposit and a block image can never disagree about what "register n" means.
        /// </remarks>
        public bool OnDepositRegister(int regNum, uint value)
        {
            cpu.DepositRegisterBlockValue(regNum, value);
            return true;
        }

        /// <summary>
        /// 20B (3RREG): read one register from the live register file. Task #14. Goes through the
        /// SAME mapping as the 21B block image / 17B deposit (CpuND500.ExtractRegisterBlockValue is
        /// the exact inverse of ApplyRegisterBlockValue), so a live read and a block write can never
        /// disagree about what "register n" means.
        /// </summary>
        /// <param name="regNum">0-based ND-500 register-block index (0 = P).</param>
        /// <param name="value">The register's current 32-bit value.</param>
        /// <returns>Always <c>true</c> - the CPU is present, so the read is live.</returns>
        public bool OnExamineRegister(int regNum, out uint value)
        {
            value = cpu.ExtractRegisterBlockValue(regNum);
            return true;
        }

        /// <summary>
        /// R2b: SAMSON start - load the per-process context block (the
        /// microcode's NEWCNTXT/CNTXTLOAD, field map [V] in
        /// CNTXT-BLOCK-DECODE-2026-07-17.md) and arm/wake the CPU. Declines
        /// (false = servicer answers the visible placeholder way) when the
        /// block is uninitialized (P == 0) - SINTRAN places the context via
        /// 14B RESIWR / direct MPM-window writes before starting.
        /// </summary>
        // -- X5PRO and the preempting kick --------------------------------------------------
        //
        // X5PRO is the mailbox cell that names the process this CPU is executing; -1 = none.
        // SINTRAN adds CPU time to that process every 20 ms (MP-P2-N500.NPL 500H2) and, when a
        // message arrives for a CPU that is executing a process of lower priority, sends
        // kick 1 instead of ringing the doorbell (ACT52, 145520).
        //
        // The microprogram's answer to that kick is ACTIVATE (MICRO-5800-B30 024723):
        // CNTXTSAVE the loaded process, OCB_CLNUP - the message in progress goes from WAITING
        // back to MSGN500 - and walk the queue. The process is neither answered nor resumed;
        // it runs again when the walk reaches its message.
        //
        // ONE DIFFERENCE, ON PURPOSE. The microprogram would execute the requeued message's
        // function again. Here the process is marked preempted and is resumed from the saved
        // registers WITHOUT applying the message's answer a second time: FUNCV, K and the
        // write-backs were applied when the process was first resumed, and it has executed
        // since. Ported from nd100x mfbus_bridge.c (mfbus_preempt_for_kick), where it was
        // measured under SINTRAN III VSX/500 L on 12-OCT-2026: seven kicks, seven resumes.

        /// <summary>Processes a kick took off the CPU, slot = X5CPU + 1.</summary>
        private readonly bool[] _preemptedByProcess = new bool[65];

        /// <summary>How many times a kick took a process off this CPU.</summary>
        public int Preempts { get; private set; }

        /// <summary>How many preempted processes were resumed through their own message.</summary>
        public int PreemptResumes { get; private set; }

        // -- a message for a CPU that is executing another process WAITS -------------------
        //
        // The microprogram takes one message at a time (ND-05.017.01 Appendix A.7): while it
        // executes a process it is not in its message loop at all. Here one queue walk can
        // start a process and then reach a second message for a different process in the same
        // pass. Declining that message made the servicer answer it, and SINTRAN then believed
        // a process had been restarted that never was - the two-user hang, and what happened
        // to every preempted process whose requeued message was reached after the process the
        // kick was sent for had been started. MEASURED 12-OCT-2026: one preempt, no resume,
        // the second terminal hung in PLACE-DOMAIN.
        //
        // Such a message is kept, left WAITING and unanswered, and put back in the queue the
        // next time the CPU is parked. Same rule as nd100x mfbus_defer_message.

        /// <summary>Messages waiting for the CPU to stop executing another process.</summary>
        private readonly System.Collections.Generic.List<uint> _deferredMessages = new System.Collections.Generic.List<uint>();

        /// <summary>How many times a message had to wait for a busy CPU.</summary>
        public int DeferredMessages { get; private set; }

        /// <summary>
        /// True when the CPU's own thread is executing a process other than the one this
        /// message names; the message is then kept for later and must be reported as taken.
        /// </summary>
        private bool DeferIfCpuBusyWithAnotherProcess(uint msgByteAddress)
        {
            if (!cpu.RunThreadActive || cpu.StopMode != StopMode.NONE || _loadedX5Cpu < 0)
                return false;
            if (servicer.Messages.ReadMessageX5Cpu(msgByteAddress) == _loadedX5Cpu)
                return false;
            if (!_deferredMessages.Contains(msgByteAddress))
                _deferredMessages.Add(msgByteAddress);
            DeferredMessages++;
            NoteMonCall($"  MESSAGE 0x{msgByteAddress:X8} for X5CPU={servicer.Messages.ReadMessageX5Cpu(msgByteAddress)} "
                + $"WAITS - the CPU is executing X5CPU={_loadedX5Cpu} ({_deferredMessages.Count} waiting)");
            return true;
        }

        /// <summary>The CPU's own thread, parked: put the waiting messages back in the queue.</summary>
        private void ReleaseDeferredMessages()
        {
            if (_deferredMessages.Count == 0)
                return;
            for (int i = 0; i < _deferredMessages.Count; i++)
                servicer.RequeueWaitingMessage(_deferredMessages[i]);
            NoteMonCall($"  {_deferredMessages.Count} waiting message(s) put back in the queue - the CPU has stopped");
            _deferredMessages.Clear();
            servicer.RequestQueueWalk();
        }

        /// <summary>The loaded process is about to execute: X5PRO := its number.</summary>
        private void NoteExecuting()
        {
            if (_loadedX5Cpu >= 0)
            {
                TravelState t = Travel;
                lock (t.Lock)
                {
                    t.EnsureSlots(_loadedX5Cpu + 2);
                    t.Owner[_loadedX5Cpu + 1] = this;   // this CPU executes it now: every other copy is stale
                }
            }
            servicer.WriteCurrentProcess(_loadedX5Cpu);
            if (!_firstExecutionLogged && _loadedX5Cpu > 0)
            {
                // Once per CPU, and it names the host thread that does it ("ND5000-CPU-st57"
                // for station 071B): the one line in a headless run's log that shows THIS
                // station executes a user process, which WHO in the monitor cannot show.
                // Process 0 is the swapper, which every CPU runs, so it is not counted.
                _firstExecutionLogged = true;
                RetroCore.Common.Logger.Dbg($"[ND-5000] {HostThreadName()} executes its first user process, X5CPU={_loadedX5Cpu}");
            }
        }

        private bool _firstExecutionLogged;

        /// <summary>The host thread this runs on, for log lines that must say which CPU acted.</summary>
        private static string HostThreadName()
        {
            string name = System.Threading.Thread.CurrentThread.Name;
            return string.IsNullOrEmpty(name) ? "thread " + System.Environment.CurrentManagedThreadId : name;
        }

        /// <summary>Set when a walk ended early; the queue is walked again when the CPU parks.</summary>
        private volatile bool _walkAgainAtPark;

        /// <inheritdoc/>
        public bool WalkMustStopCpuIsExecuting()
        {
            // Only with the CPU's own run thread: without one nothing executes between two
            // messages and the walk is the only thing that happens (the single-thread tests).
            if (!cpu.RunThreadActive || cpu.StopMode != StopMode.NONE || _loadedX5Cpu < 0)
                return false;
            _walkAgainAtPark = true;
            return true;
        }

        /// <inheritdoc/>
        public void OnPreemptKick()
        {
            // Frame-delivery thread: ask only. A CPU that is parked has nothing to take off.
            if (cpu.StopMode == StopMode.NONE && _loadedX5Cpu >= 0)
            {
                cpu.PreemptRequested = true;
                cpu.WakeRunThread();
            }
        }

        /// <summary>The CPU's own thread, between two instructions.</summary>
        private void PreemptLoadedProcess()
        {
            if (cpu.StopMode != StopMode.NONE || _loadedX5Cpu < 0)
                return;   // it stopped by itself in the meantime

            int process = _loadedX5Cpu;
            SaveLoadedProcessContextOnStop("kick 1 preempt");        // CNTXTSAVE
            if (process + 1 < _preemptedByProcess.Length)
                _preemptedByProcess[process + 1] = true;
            cpu.SetStopMode(cpu.StopMode | StopMode.WAIT);
            servicer.WriteCurrentProcess(-1);

            uint msg = servicer.GetProcessMessageAddress((ushort)process);
            bool requeued = servicer.RequeueWaitingMessage(msg);     // OCB_CLNUP
            Preempts++;
            string preemptLine = $"{HostThreadName()}: KICK PREEMPTS X5CPU={process} at P=0x{cpu.regs.PC:X8}: context saved, "
                + $"X5PRO:=-1, message 0x{msg:X8} "
                + (requeued ? "N5STA 2 -> 1, back in the queue" : "NOT requeued - it was not WAITING")
                + $" (preempt #{Preempts})";
            NoteMonCall("  " + preemptLine);
            RetroCore.Common.Logger.Dbg("[ND-5000] " + preemptLine);
        }

        /// <summary>
        /// A start-class or restart message for a process a kick took off the CPU: resume it
        /// from the saved registers, whatever the message's function, and apply no answer.
        /// </summary>
        /// <returns>True when the message was for a preempted process and it now runs.</returns>
        private bool TryResumePreempted(uint msgByteAddress)
        {
            ushort process = servicer.Messages.ReadMessageX5Cpu(msgByteAddress);
            if (process + 1 >= _preemptedByProcess.Length || !_preemptedByProcess[process + 1])
                return false;
            if ((cpu.StopMode & StopMode.WAIT) == 0)
                return false;   // the CPU is executing another process: this message waits
            if (!SwitchToProcessIfNeeded(process))
                return false;

            _preemptedByProcess[process + 1] = false;
            PreemptResumes++;
            string resumeLine = $"{HostThreadName()}: RESUME PREEMPTED X5CPU={process} at P=0x{cpu.regs.PC:X8} "
                + $"(msg=0x{msgByteAddress:X8}) - no answer applied (resume #{PreemptResumes})";
            NoteMonCall("  " + resumeLine);
            RetroCore.Common.Logger.Dbg("[ND-5000] " + resumeLine);
            cpu.ArmActivationTrapCheck();
            NoteExecuting();
            cpu.SetStopMode(cpu.StopMode & ~StopMode.WAIT);
            if (cpu.RunThreadActive)
                cpu.WakeRunThread();
            return true;
        }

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

        /// <summary>
        /// M2: 3MONCO restart-after-MON-call - apply the ND-100's answer to the
        /// parked process and resume it (the microcode's MSG_CONMC -> NEWCNTXT
        /// -> EXECUTE): write-back pairs into process memory, FUNCV -> I1 (the
        /// microcode's X1 naming - same physical register, see Registers.I1),
        /// KFLIP -> the K flag, then un-park (clear WAIT) and ring the doorbell.
        /// The process resumes at the instruction after the CALLG - the parked
        /// PC is already there (the CALLG completed before parking).
        /// </summary>
        /// <summary>
        /// Which process's registers the CPU is currently holding - the microcode's AM#10.
        /// -1 until the first start, so the first switch has nothing to save.
        /// </summary>
        private int _loadedX5Cpu = -1;

        // ─────────────────────────────────────────────────────────────────────────
        // PAGE-IN COUPLING (RETROCORE_ND500_PAGEIN_COUPLE, env-gated OFF by default).
        //
        // Root cause (measured end-to-end with peer nd500uc-b3, 2026-09-10): the guest ND-500
        // swapper (process PS=3) populates a faulted segment's page-table entries in a LATE BATCH,
        // well after the faulter (e.g. CONVERT-DOM, PS=10) is resumed and re-executes its faulting
        // instruction. Without coupling, the faulter re-faults before the populate lands, churns
        // SINTRAN with repeated page-fault messages (measured: 16 page-ins for 7 pages), and SINTRAN
        // gives up with "NO SUCH PAGE". The read-only segment survives only by ordering luck.
        //
        // FIX: when a process parks on a PS_ASI page-not-present fault, register the PTE it waits on
        // (HOOK 2). Gate its resume on that PTE actually becoming present (HOOK 3) - hold it parked
        // instead of letting it re-fault and churn. Re-check waiters whenever any process stops
        // (HOOK 4): the swapper's stop after its populate burst clears the wait so the next resume
        // proceeds. A per-wait bound falls back to the old behaviour if the PTE never appears, so a
        // stale registration can never deadlock (never worse than today).
        // ─────────────────────────────────────────────────────────────────────────
        internal static bool PageWaitTrialIsOn => _pageinCouple;
        private static readonly bool _pageinCouple =
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RETROCORE_ND500_PAGEIN_COUPLE"))
            && Environment.GetEnvironmentVariable("RETROCORE_ND500_PAGEIN_COUPLE") != "0";

        /// <summary>X5Cpu -> (PTE physical address it is parked waiting on, remaining re-check bound).</summary>
        private readonly System.Collections.Generic.Dictionary<int, (uint PteAddr, int Left)> _pageinWaits
            = new System.Collections.Generic.Dictionary<int, (uint, int)>();

        /// <summary>Re-checks (process-stops) to hold a faulter parked before giving up the gate and
        /// letting it resume anyway (= the old churn/NO-SUCH-PAGE path, never worse than today).</summary>
        private const int PageinWaitMaxRechecks = 4096;

        // MEASURED (peer convFB, the "now present after N recheck(s)" log): a legit disk-backed fn2
        // page-in clears its wait in 2-3 RE-CHECKS (an earlier "~18" was BRIDGE EVENTS, not rechecks -
        // several bridge events pass per recheck). Kept as a reference for tuning PageinWaitMaxRechecks.

        /// <summary>x5cpu -&gt; station-poll count since its wait parked. Separate from the stop-driven
        /// Left counter because the two are driven by different clocks and must not share state.</summary>
        private readonly System.Collections.Generic.Dictionary<int, int> _pageinPollCounts
            = new System.Collections.Generic.Dictionary<int, int>();

        /// <summary>DIAGNOSTIC one-shot: proves whether the station-write hook actually reaches
        /// OnStationPollTick (and on which bridge instance / with what wait set). Remove once green.</summary>
        private bool _onStationPollTickEverLogged;

        /// <summary>The bridge whose page-in coupling is currently active. A station-write poll can
        /// arrive on a DIFFERENT NDBus interface instance than the one servicing the CPU - there are two
        /// station classes (OctobusND5000Station and NDBusND500IF), each with its OWN servicer and its
        /// own AttachRealCpu bridge, and the ND-100's 3022 status/control writes were landing on a bridge
        /// with an empty _pageinWaits (diagnostic: couple=True waits=0) while the servicing bridge held
        /// the real wait. Routing through servicer.ProcessHost cannot bridge that (separate servicers).
        /// So the servicing bridge publishes itself HERE when it registers a wait, and any station write
        /// drives THIS one. With several ND-5000 CPUs each CPU has a bridge of its own and each
        /// can hold a wait, so this is every bridge that has registered one, not the last one:
        /// a single slot let the newest bridge take the poll away from the others. Replaced
        /// whole under <see cref="s_couplingLock"/> and read without it.</summary>
        private static Nd500CpuProcessBridge[] s_couplingBridges = new Nd500CpuProcessBridge[0];
        private static readonly object s_couplingLock = new object();

        private static void PublishCouplingBridge(Nd500CpuProcessBridge bridge)
        {
            lock (s_couplingLock)
            {
                Nd500CpuProcessBridge[] now = s_couplingBridges;
                if (System.Array.IndexOf(now, bridge) >= 0) return;
                var next = new Nd500CpuProcessBridge[now.Length + 1];
                System.Array.Copy(now, next, now.Length);
                next[now.Length] = bridge;
                System.Threading.Volatile.Write(ref s_couplingBridges, next);
            }
        }

        /// <summary>DIAGNOSTIC: total station-write poll calls, to log the cadence every N calls.</summary>
        internal static long s_pollCallCount;

        /// <summary>DIAGNOSTIC one-shot: emits a BUILD MARKER on the first RegisterPageinWait so a run's
        /// trail proves WHICH coupling binary is loaded (stale-DLL trap guard). If the marker line is
        /// absent from a run, the built binary does not contain these edits.</summary>
        private static bool s_buildMarkerLogged;

        /// <summary>Drive the active coupling's poll fallback from a station register WRITE on ANY
        /// NDBus interface instance (see <see cref="s_couplingBridges"/>). No-op when no coupling
        /// is active.</summary>
        internal static void PollActiveCouplingFromStationWrite()
        {
            Nd500CpuProcessBridge[] bridges = System.Threading.Volatile.Read(ref s_couplingBridges);
            long n = ++s_pollCallCount;
            for (int i = 0; i < bridges.Length; i++)
            {
                Nd500CpuProcessBridge b = bridges[i];
                // DIAGNOSTIC every 512 calls: proves the write hook keeps calling us through the spin (count
                // climbs), the active bridge stays set (not null/stale), and whether its wait set includes
                // the parked seg9 wait - splitting "hook stops firing" vs "bridge stale" vs "increment bug".
                if ((n % 512) == 0)
                    b.NoteMonCall($"  PAGEIN-COUPLE: station-write poll-tick #{n}, activeBridge=set, waits={b._pageinWaits.Count}");
                b.OnStationPollTick();
            }
        }

        /// <summary>RELEASE a still-absent held wait after this many STATION POLLS with no page-in, so the
        /// faulter resumes the normal way (it no longer demand-zeroes the page - that hack was removed
        /// 2026-09-18, see CpuND500.GrowableSegments.cs). The history of the number follows.
        /// The stop-driven RecheckPageinWaits freezes once the convert parks (process stops cease while
        /// the swapper spins), so the reliable driver is the octobus station poll, which keeps ticking
        /// through the spin (~1 STATUS read / 120 ND-100 instrs, thousands available). MEASURED (peer
        /// convWIN): ONE legit disk-backed page-in spans ~180-210 station polls, so 1000 is a ~5x margin
        /// MEASURED refinement: legit disk-backed page-ins now clear via the STOP path ("2-3 recheck(s)")
        /// and never accrue meaningful station polls, so the ONLY wait that ever reaches a high station-
        /// poll count is the genuinely-stuck FRESH output page - there is NO legit wait competing, so a
        /// low N has no false-positive risk. And the EFFECTIVE accrual is only ~30/min (the tick fires
        /// millions of times but most reads catch _pageinWaits transiently empty across the 3022-write /
        /// octobus-servicer thread boundary and skip), so a high N is unreachable in a run: at N=1000 the
        /// seg9 wait reached only ~512 in 16 min and never fired. 256 is provably reachable (seg9 hit 256
        /// this run) and safe. Retune from the logged poll count on the release line.</summary>
        private const int PageinReleaseAfterPolls = 256;

        /// <summary>Serializes ALL access to _pageinWaits / _pageinPollCounts across the two threads that
        /// touch the coupling: the octobus servicer thread (RegisterPageinWait / RecheckPageinWaits /
        /// PageinGateHoldsResume) and the ND-100 3022-register-WRITE thread (OnStationPollTick via the
        /// static station-write hook). Without it the write thread read STALE state - it missed the
        /// servicer's REMOVAL of a backed page's wait after its page-in landed, kept counting the stale
        /// wait to N, and (when the since-removed demand-zero fallback existed) zeroed an already-paged-in
        /// page (corruption). Held briefly (dict ops + a physical PTE read).</summary>
        private readonly object _pageinLock = new object();

        /// <summary>HOOK 2: record the PTE the just-parked process is waiting on, after a PS_ASI
        /// page-not-present fault. Physical PTE address from the MMU latch, so the presence re-check
        /// needs no context. No-op unless the coupling is enabled and the latch is a real not-present.</summary>
        private void RegisterPageinWait()
        {
            if (!_pageinCouple || _loadedX5Cpu < 0) return;
            if (!s_buildMarkerLogged)
            {
                s_buildMarkerLogged = true;
                NoteMonCall("  PAGEIN-COUPLE BUILD-MARKER rev-C: ND-100-instruction-loop driver (every 512 instrs) + lock + TryEnter + no Count pre-check. If this line is ABSENT from a run, the binary is STALE (these edits did not compile in).");
            }
            uint pte = cpu.LastPageFaultPteAddress;
            if (pte == 0) return;                       // not a PS_ASI not-present fault
            bool parked = false;
            lock (_pageinLock)
            {
                if (cpu.IsPtePresent(pte)) return;      // already populated - nothing to wait for
                _pageinWaits[_loadedX5Cpu] = (pte, PageinWaitMaxRechecks);
                PublishCouplingBridge(this);            // publish THIS servicing bridge so a station write on any interface instance drives it
                parked = true;
            }
            if (parked)
                NoteMonCall($"  PAGEIN-COUPLE: X5CPU={_loadedX5Cpu} parks waiting on PTE@0x{pte:X8}");
        }

        /// <summary>HOOK 3: true when this resume must STAY PARKED because the process is waiting on a
        /// PTE the swapper has not populated yet. Releases (unregisters) the wait once the PTE is
        /// present so the resume then proceeds normally.</summary>
        private bool PageinGateHoldsResume(int x5cpu)
        {
            if (!_pageinCouple) return false;
            lock (_pageinLock)
            {
                if (!_pageinWaits.TryGetValue(x5cpu, out var w)) return false;
                if (cpu.IsPtePresent(w.PteAddr))
                {
                    _pageinWaits.Remove(x5cpu);
                    _pageinPollCounts.Remove(x5cpu);
                    NoteMonCall($"  PAGEIN-COUPLE: PTE@0x{w.PteAddr:X8} present, releasing X5CPU={x5cpu} to resume");
                    return false;
                }
                NoteMonCall($"  PAGEIN-COUPLE: PTE@0x{w.PteAddr:X8} still absent, holding X5CPU={x5cpu} parked");
                return true;
            }
        }

        /// <summary>HOOK 4: on any process stop, drop a wait whose PTE the swapper has now populated
        /// (so the next resume of that process proceeds), and time out a wait whose PTE never appears
        /// (fall back to the old resume). Context-switch-free, so it is safe to call mid-stop.</summary>
        private void RecheckPageinWaits()
        {
            if (!_pageinCouple) return;
            lock (_pageinLock)
            {
                if (_pageinWaits.Count == 0) return;
                System.Collections.Generic.List<int> drop = null;
                foreach (var kv in _pageinWaits)
                {
                    int elapsed = PageinWaitMaxRechecks - kv.Value.Left;   // re-checks since this wait registered
                    if (cpu.IsPtePresent(kv.Value.PteAddr))
                    {
                        // A real swapper page-in landed - clear the wait AND its poll count under the lock,
                        // so the station-write poll thread SEES the clear and never counts a stale wait for
                        // this (now-backed) page. This is the fix for the cross-thread false positive.
                        (drop ??= new System.Collections.Generic.List<int>()).Add(kv.Key);
                        _pageinPollCounts.Remove(kv.Key);
                        NoteMonCall($"  PAGEIN-COUPLE: PTE@0x{kv.Value.PteAddr:X8} now present after {elapsed} recheck(s), clearing wait for X5CPU={kv.Key} (next resume proceeds)");
                    }
                    else if (kv.Value.Left <= 1)
                    {
                        (drop ??= new System.Collections.Generic.List<int>()).Add(kv.Key);
                        _pageinPollCounts.Remove(kv.Key);
                        NoteMonCall($"  PAGEIN-COUPLE: wait for X5CPU={kv.Key} timed out after {elapsed} recheck(s) (PTE never populated), falling back to normal resume");
                    }
                    else
                    {
                        _pageinWaits[kv.Key] = (kv.Value.PteAddr, kv.Value.Left - 1);
                    }
                    // NOTE: the poll-count release is driven from OnStationPollTick, not from here -
                    // stop-driven rechecks freeze once the convert parks and stops cease, while the
                    // station-write poll keeps ticking through the spin.
                }
                if (drop != null)
                    foreach (int x5 in drop) _pageinWaits.Remove(x5);
            }
        }

        /// <summary>POLL-DRIVEN fallback driver, called from the octobus station poll (the ND-100's
        /// STATUS-register reads), which keeps ticking through the whole spin - unlike RecheckPageinWaits,
        /// which is stop-driven and freezes once the convert parks and process stops cease. For each held
        /// wait it clears the wait if a page-in has landed, else counts station polls and RELEASES the wait
        /// once no page-in came within PageinReleaseAfterPolls polls, so the faulter resumes the normal way
        /// (it used to demand-zero the page there; removed 2026-09-18). Logs on the clear and the release.
        /// Runs under the WAIT-parked invariant on the ND-100 path, the same lock-free context the coupling
        /// already mutates _pageinWaits + page tables from today.</summary>
        public void OnStationPollTick()
        {
            if (!_onStationPollTickEverLogged)
            {
                _onStationPollTickEverLogged = true;
                NoteMonCall($"  PAGEIN-COUPLE: OnStationPollTick FIRST invocation (couple={_pageinCouple}, waits={_pageinWaits.Count}) - the station-write hook reaches the coupling");
            }
            if (!_pageinCouple) return;
            // NO lock-free Count pre-check here. A racy _pageinWaits.Count read does NOT see the servicer
            // thread's ADD of a wait (cross-thread, no memory barrier), so it read a STALE 0 and skipped
            // EVERY tick - the seg9 accrual then never climbed (measured: the racy "waits=0 on 7/8 ticks"
            // is that same stale read). TryEnter below already makes this path NON-BLOCKING (so there is
            // no boot-time contention to avoid), and the Count check UNDER the lock is memory-consistent
            // (it sees the wait), so we rely on that instead of a stale pre-check.
            // NON-BLOCKING on the hot per-write path: if the servicer thread currently holds the lock
            // (it is clearing boot-time source-read waits - there are always ~34 at boot, so Count!=0 does
            // NOT keep us off the lock), SKIP this tick rather than BLOCK the octobus WRITE thread.
            // Blocking here shifted the ND-100/ND-500 boot timing and flipped the convert off its one-shot
            // device-0 read onto the interactive input path (4 flakes in a row began exactly at the
            // blocking-lock builds). A skipped tick is harmless - it only slightly slows the stuck-page
            // accrual and N=256 has margin (a racy skip is already established safe). The servicer side
            // (RegisterPageinWait / RecheckPageinWaits / PageinGateHoldsResume) keeps the BLOCKING lock.
            if (!System.Threading.Monitor.TryEnter(_pageinLock))
                return;
            try
            {
                // The lock makes the reads CONSISTENT with the servicer thread's mutations - it now sees
                // the servicer's clear of a backed page's wait. Keep the no-clear-on-empty invariant:
                // never wipe the per-PTE counts on a transient read; a count is removed only when its
                // PTE resolves (present) or the wait is released. On empty, skip this tick.
                if (_pageinWaits.Count == 0) return;
                System.Collections.Generic.List<int> drop = null;
                foreach (var kv in _pageinWaits)
                {
                    int x5 = kv.Key;
                    uint pte = kv.Value.PteAddr;
                    if (cpu.IsPtePresent(pte))
                    {
                        int seen = _pageinPollCounts.TryGetValue(x5, out var q) ? q : 0;
                        (drop ??= new System.Collections.Generic.List<int>()).Add(x5);
                        _pageinPollCounts.Remove(x5);
                        NoteMonCall($"  PAGEIN-COUPLE: PTE@0x{pte:X8} now present after {seen} station poll(s), clearing wait for X5CPU={x5} (next resume proceeds)");
                        continue;
                    }
                    int polls = (_pageinPollCounts.TryGetValue(x5, out var p) ? p : 0) + 1;
                    if (polls >= PageinReleaseAfterPolls)
                    {
                        // No page-in came: stop holding this faulter and let it resume the normal way.
                        // Nothing is written to the page table here - SINTRAN owns that. One per tick.
                        (drop ??= new System.Collections.Generic.List<int>()).Add(x5);
                        _pageinPollCounts.Remove(x5);
                        NoteMonCall($"  PAGEIN-COUPLE: PTE@0x{pte:X8} still absent after {polls} station poll(s) (no page-in), releasing X5CPU={x5} to resume normally");
                        break;
                    }
                    _pageinPollCounts[x5] = polls;
                    // DIAGNOSTIC: log the accrual every 256 polls so a run SHOWS the held wait's count
                    // climbing toward the threshold (else it is invisible until the release).
                    if ((polls & 0xFF) == 0)
                        NoteMonCall($"  PAGEIN-COUPLE: X5CPU={x5} PTE@0x{pte:X8} still held, {polls} station poll(s) accrued (of {PageinReleaseAfterPolls}); waits={_pageinWaits.Count}");
                }
                if (drop != null)
                    foreach (int x5 in drop) _pageinWaits.Remove(x5);
            }
            finally
            {
                System.Threading.Monitor.Exit(_pageinLock);
            }
        }

        /// <summary>Remember whose context the CPU now holds (call after any load).</summary>
        /// <remarks>
        /// Mirrored into the servicer, which needs it to answer a trap on the FAULTING PROCESS'S
        /// own message when its single ActiveProcessMessageAddress has already been cleared. The
        /// bridge is the only thing that knows which context is loaded, so it is the only thing
        /// that can tell the servicer.
        /// </remarks>
        internal void NoteLoadedProcess(ushort x5cpu)
        {
            // A START in this slot is a new program: the previous program's trap-enable snapshot
            // must not come back. With no snapshot the live values stay, as they always did.
            {
                TravelState t = Travel;
                lock (t.Lock)
                {
                    if (x5cpu + 1 < t.TrapEnables.Length)
                        t.TrapEnables[x5cpu + 1] = null;
                }
            }
            SwapPendingCallState(OwnedLoadedProcess(), x5cpu);
            // This is the START path: a process loaded from its block begins with no CALL in
            // flight, whatever the slot's previous program left behind.
            cpu.PendingCallReturnAddress = 0;
            cpu.PendingCallArgCount = 0;
            cpu.PendingCallAnchor = 0;
            _loadedX5Cpu = x5cpu;
            servicer.TrapProcessX5Cpu = x5cpu;
        }

        // THE CALL/ENTRY INTERLOCK IS PER PROCESS, AND THE CONTEXT BLOCK DOES NOT CARRY IT.
        //
        // CpuND500 keeps "a CALL is in flight" in four host-side fields (PendingCallReturnAddress,
        // PendingCallArgCount, PendingCallArgAddresses, PendingCallAnchor). A process that
        // page-faults on its callee's entry fetch parks with them LIVE (Call.cs aborts after
        // setting them). When another process is then loaded, ITS next page fault is redirected
        // to the first one's anchor (CpuND500.Trap.cs, the PendingCallAnchor rule) and it restarts
        // at the other program's CALL site. One user never sees this; two do. Found by the
        // 2026-09-19 two-process audit. Slot = X5CPU + 1, like the write-back tables.
        //
        // AND IT TRAVELS WITH THE PROCESS, NOT WITH THE CPU.
        //
        // SINTRAN queues the message of a process that is not bound to a CPU on the active CPU
        // with the shortest execution queue (RP-P2-N500.NPL 127404-127447). The swapper is not
        // bound: when CPU 1 is busy its next restart goes to CPU 2. MEASURED 12-OCT-2026, four
        // CPUs, four users started 5 s apart: station 071B took the swapper's 3MONCO
        // ("CONTEXT SWITCH X5CPU=2 -> 0") while station 070B still held the swapper as its
        // loaded process. Each bridge kept these tables for itself, and each trusted "the
        // process I have loaded is the one the message names, nothing to do" - so station 070B
        // later resumed the swapper from registers that were one or more stops old. The users
        // then hung, or got "Illegal physical segment".
        //
        // So the tables are one set per shared memory, and so is the record of which bridge
        // executed each process last (TravelState.Owner). A bridge that is not the last one to
        // have executed its loaded process holds a stale copy: it reloads from the context
        // block and from these tables, and it never saves that copy anywhere.
        private sealed class TravelState
        {
            public readonly object Lock = new object();
            public Nd500CpuProcessBridge[] Owner = new Nd500CpuProcessBridge[8];
            public uint[] PendingCallReturn = new uint[8];
            public uint[] PendingCallArgCount = new uint[8];
            public uint[] PendingCallAnchor = new uint[8];
            public uint[][] PendingCallArgs = new uint[8][];
            public uint[][] TrapEnables = new uint[8][];

            public void EnsureSlots(int need)
            {
                if (need <= PendingCallReturn.Length) return;
                int size = PendingCallReturn.Length;
                while (size < need) size *= 2;
                System.Array.Resize(ref Owner, size);
                System.Array.Resize(ref PendingCallReturn, size);
                System.Array.Resize(ref PendingCallArgCount, size);
                System.Array.Resize(ref PendingCallAnchor, size);
                System.Array.Resize(ref PendingCallArgs, size);
                System.Array.Resize(ref TrapEnables, size);
            }
        }

        /// <summary>One <see cref="TravelState"/> per shared memory, found by the memory object.</summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, TravelState> s_travelByMemory
            = new System.Runtime.CompilerServices.ConditionalWeakTable<object, TravelState>();

        private TravelState _travel;
        private object _travelMemory;

        /// <summary>
        /// The tables for the memory this CPU is on. A CPU with no shared memory has a set of its
        /// own, which is what every bridge had before. Looked up again if the memory changed.
        /// </summary>
        private TravelState Travel
        {
            get
            {
                object memory = cpu.SharedMemoryIdentity;
                if (_travel == null || !ReferenceEquals(memory, _travelMemory))
                {
                    _travelMemory = memory;
                    _travel = memory == null ? new TravelState() : s_travelByMemory.GetValue(memory, _ => new TravelState());
                }
                return _travel;
            }
        }

        /// <summary>
        /// True when this bridge is the last one to have executed <paramref name="x5cpu"/>, or
        /// nobody has yet. False means another CPU has executed it since, and what this CPU
        /// holds of it is out of date.
        /// </summary>
        private bool OwnsProcess(int x5cpu)
        {
            if (x5cpu < 0) return true;
            TravelState t = Travel;
            lock (t.Lock)
            {
                if (x5cpu + 1 >= t.Owner.Length) return true;
                Nd500CpuProcessBridge owner = t.Owner[x5cpu + 1];
                return owner == null || ReferenceEquals(owner, this);
            }
        }

        /// <summary>The loaded process if this bridge may save it, else -1 (nothing loaded, or a stale copy).</summary>
        private int OwnedLoadedProcess() => OwnsProcess(_loadedX5Cpu) ? _loadedX5Cpu : -1;

        /// <summary>How many times this CPU found its loaded process had run on another CPU and reloaded it.</summary>
        public int StaleReloads { get; private set; }

        /// <summary>
        /// The "from" half of <see cref="SwapPendingCallState"/> alone: what the context block
        /// does not carry of the process that just stopped goes into the shared tables, so the
        /// CPU that gets its next message - which may be another one - finds it there.
        /// </summary>
        private void SaveTravelState(int x5cpu)
        {
            if (x5cpu >= 0)
                SwapPendingCallState(x5cpu, int.MinValue, saveOnly: true);
        }

        private void SwapPendingCallState(int fromX5Cpu, int toX5Cpu, bool saveOnly = false)
        {
            if (fromX5Cpu == toX5Cpu)
                return;
            TravelState travel = Travel;
            lock (travel.Lock)
            {
                travel.EnsureSlots((fromX5Cpu > toX5Cpu ? fromX5Cpu : toX5Cpu) + 2);
                SwapPendingCallStateLocked(travel, fromX5Cpu, toX5Cpu, saveOnly);
            }
        }

        private void SwapPendingCallStateLocked(TravelState travel, int fromX5Cpu, int toX5Cpu, bool saveOnly)
        {
            uint[] _pendingCallReturnByProcess = travel.PendingCallReturn;
            uint[] _pendingCallArgCountByProcess = travel.PendingCallArgCount;
            uint[] _pendingCallAnchorByProcess = travel.PendingCallAnchor;
            uint[][] _pendingCallArgsByProcess = travel.PendingCallArgs;
            uint[][] _trapEnablesByProcess = travel.TrapEnables;

            // THE TRAP-ENABLE REGISTERS TRAVEL THE SAME WAY. OTE1/2, CTE1/2, MTE1/2 and TEMM1/2
            // are not in the slots SaveProcessContextBlock writes, and the load deliberately does
            // not refill them from the PCB (that reset a running program's own `ote1:=` to
            // SINTRAN's static zeros - CpuND500.ProcessControl.cs, standoff 283). So they LEAKED
            // from one process into the next: InvokeTrapHandler zeroes OTE, and a process parked
            // inside its handler left OTE = 0 for whoever ran next. A process seen for the first
            // time has no snapshot and keeps the live values, which is what always happened.
            if (fromX5Cpu >= 0)
            {
                uint[] te = _trapEnablesByProcess[fromX5Cpu + 1];
                if (te == null)
                    _trapEnablesByProcess[fromX5Cpu + 1] = te = new uint[8];
                te[0] = cpu.regs.OTE1; te[1] = cpu.regs.OTE2;
                te[2] = cpu.regs.CTE1; te[3] = cpu.regs.CTE2;
                te[4] = cpu.regs.MTE1; te[5] = cpu.regs.MTE2;
                te[6] = cpu.regs.TEMM1; te[7] = cpu.regs.TEMM2;
            }
            if (!saveOnly)
            {
                uint[] te = toX5Cpu >= 0 ? _trapEnablesByProcess[toX5Cpu + 1] : null;
                if (te != null)
                {
                    cpu.regs.OTE1 = te[0]; cpu.regs.OTE2 = te[1];
                    cpu.regs.CTE1 = te[2]; cpu.regs.CTE2 = te[3];
                    cpu.regs.MTE1 = te[4]; cpu.regs.MTE2 = te[5];
                    cpu.regs.TEMM1 = te[6]; cpu.regs.TEMM2 = te[7];
                }
            }

            if (fromX5Cpu >= 0)
            {
                int s = fromX5Cpu + 1;
                uint argc = cpu.PendingCallArgCount;
                _pendingCallArgCountByProcess[s] = argc;
                _pendingCallAnchorByProcess[s] = cpu.PendingCallAnchor;
                _pendingCallReturnByProcess[s] = cpu.PendingCallReturnAddress;
                uint[] live = cpu.PendingCallArgAddresses;
                int n = live == null ? 0 : (argc < (uint)live.Length ? (int)argc : live.Length);
                uint[] kept = _pendingCallArgsByProcess[s];
                if (kept == null || kept.Length < n)
                    _pendingCallArgsByProcess[s] = kept = new uint[n < 16 ? 16 : n];
                for (int i = 0; i < n; i++)
                    kept[i] = live[i];
            }

            if (!saveOnly)
            {
                int d = toX5Cpu + 1;
                uint argc = _pendingCallArgCountByProcess[d];
                uint[] kept = _pendingCallArgsByProcess[d];
                uint[] live = cpu.PendingCallArgAddresses;
                for (int i = 0; kept != null && live != null && i < argc && i < kept.Length && i < live.Length; i++)
                    live[i] = kept[i];
                // Return address FIRST: its setter clears the anchor when given zero.
                cpu.PendingCallReturnAddress = _pendingCallReturnByProcess[d];
                cpu.PendingCallArgCount = argc;
                cpu.PendingCallAnchor = _pendingCallAnchorByProcess[d];
            }
        }

        /// <summary>
        /// CNTXTSAVE-ON-STOP. Write the live registers into the RUNNING process's own context
        /// block whenever it parks - a monitor-call stop or a trap stop.
        ///
        /// The switch at 011473B saves the outgoing process, which covers a process that is
        /// switched away from. It does NOT cover one that parked earlier and is switched back
        /// IN later: its block still holds whatever was last written there, which for the
        /// swapper is its original entry P from the very first start. Measured on cpu-stat -
        /// after the domain page-faults, a 3MONCO restart for the swapper switched to a block
        /// still holding P=0x08000004 (the swapper's ENTRY), so the swapper restarted from
        /// scratch instead of resuming its page-fault service. SINTRAN then saw nothing come
        /// back and fell into polling 3RMICV on the timeout block at 0x00424130.
        ///
        /// This is the gap the R2-6 note in OnStartProcessND5000 names ("more faithful than a
        /// reload until the save path lands") and calls R2-5. Saving at the park keeps every
        /// block current, so a later load resumes where the process actually was.
        /// </summary>
        /// <param name="why">Why the process parked - goes in the diagnostic line.</param>
        /// <param name="retryFaultingInstruction">
        /// True for a park on a RETRYABLE fault (page fault, protect violation): the process must
        /// resume ON the instruction that failed, so P1 - not regs.PC - is what goes in the context
        /// block's P slot. See SaveProcessContextBlock's overrideP for the measurement; in short,
        /// saving regs.PC made CPU-STAT skip the CALL at its own entry point, which left B=0 and
        /// turned into a bogus segment-0 protect violation two instructions later.
        /// False for a MON-call park, which resumes AFTER the CALLG and must keep regs.PC.
        /// </param>
        private void SaveLoadedProcessContextOnStop(string why, bool retryFaultingInstruction = false)
        {
            if (_loadedX5Cpu < 0)
            {
                // A SKIPPED SAVE MUST NOT BE SILENT.
                //
                // Measured, standoff 255/256: the first MON 377B arrives with _loadedX5Cpu = -1,
                // so this returns without saving and the CALLG return address 0x08008255 is lost.
                // The restart's CONTEXT SWITCH then loads P from the process context block, which
                // still holds the ENTRY POINT 0x08000004 - so the swapper re-runs its own
                // initialisation, zeroes SWPINFO at 0x080081B8, asks the identical MON 377B again,
                // and can never make progress.
                //
                // The bug is not here - this guard is correct, you cannot save a context you do
                // not know you hold. The bug is that nothing told the bridge process 0 was loaded.
                // But an invisible skip is what let it hide, so it gets a line.
                NoteMonCall($"  CONTEXT SAVE SKIPPED - no loaded process (_loadedX5Cpu=-1), "
                    + $"regs.PC=0x{cpu.regs.PC:X8} IS BEING DISCARDED ({why})");
                return;
            }
            // P1 is only meaningful when a trap actually latched it; fall back to regs.PC rather
            // than write a zero P, which would restart the process at address 0.
            uint? overrideP = retryFaultingInstruction && cpu.Registers.P1 != 0
                ? cpu.Registers.P1
                : (uint?)null;
            cpu.SaveProcessContextBlock(servicer.GetProcessContextAddress((ushort)_loadedX5Cpu), overrideP);
            // The program's own trap enables into its domain information table, where SINTRAN's
            // swapper reads bit 29 (PRT) after a page fault - see StoreOwnTrapEnablesInDIT.
            cpu.StoreOwnTrapEnablesInDIT();
            SaveTravelState(_loadedX5Cpu);   // the next message for it may go to another CPU
            NoteMonCall($"  CONTEXT SAVE X5CPU={_loadedX5Cpu} P=0x{overrideP ?? cpu.regs.PC:X8} "
                + $"(regs.PC=0x{cpu.regs.PC:X8} P1=0x{cpu.Registers.P1:X8} retry={retryFaultingInstruction}) ({why})");
            // PAGE-IN COUPLING (HOOK 4): a process just stopped - re-check parked faulters. When the
            // guest swapper stops after its late populate burst, any waiter whose PTE is now present
            // has its wait cleared so its next 3TRACO resumes cleanly; a wait whose PTE never appears
            // times out (bound) and falls back to the old resume. Context-switch-free, safe here.
            RecheckPageinWaits();
        }

        /// <summary>
        /// THE CONTEXT SWITCH - microcode 011473B, on the prologue that 3START, 3TRACO, 3MONCO
        /// and 3WMONCO all enter (010207B/010210B):
        ///
        ///   011473  is AM#10 == AM#22 ?    loaded process vs wanted process
        ///   011474  if same -> POPRET      save AND load both skipped
        ///           else CALL 010330B      SAVE  to AM#10 &lt;&lt; 8
        ///   011477  CALL 010337B           LOAD from AM#22 &lt;&lt; 8
        ///   011500  AM#10 := AM#22
        ///
        /// So a monitor-call restart naming a DIFFERENT process switches context exactly like a
        /// start does. Without it, resuming such a restart runs whichever registers happen to be
        /// loaded: measured on cpu-stat, the domain page-faults and parks, SINTRAN sends a
        /// 3MONCO for the SWAPPER, and the domain re-executes from its own faulting PC.
        ///
        /// Returns false when the wanted process has no usable context block, so the caller can
        /// decline rather than resume something arbitrary.
        /// </summary>
        private bool SwitchToProcessIfNeeded(ushort wantedX5Cpu)
        {
            // What this CPU holds is only good if no other CPU has executed that process since
            // (see TravelState). A stale copy is reloaded when it is the wanted process, and is
            // never saved: the block and the tables already hold the newer state.
            int ownedLoaded = OwnedLoadedProcess();
            bool stale = _loadedX5Cpu >= 0 && ownedLoaded < 0;
            if (_loadedX5Cpu == wantedX5Cpu && !stale)
                return true; // 011474B true side: nothing to do

            if (stale)
            {
                StaleReloads++;
                string staleLine = $"{HostThreadName()}: X5CPU={_loadedX5Cpu} has executed on another CPU since this one "
                    + $"held it - its copy here is dropped, X5CPU={wantedX5Cpu} is loaded from its block (#{StaleReloads})";
                NoteMonCall("  " + staleLine);
                if (StaleReloads <= 8)
                    RetroCore.Common.Logger.Dbg("[ND-5000] " + staleLine);
            }
            if (ownedLoaded >= 0)
            {
                cpu.SaveProcessContextBlock(servicer.GetProcessContextAddress((ushort)ownedLoaded));
                // Before the load below re-declares the table base for the wanted process.
                cpu.StoreOwnTrapEnablesInDIT();
            }
            // (Loaded, and left stopped: every caller lets the CPU run when it is done.)
            if (!cpu.StartProcessFromContextBlock(servicer.GetProcessContextAddress(wantedX5Cpu), run: false))
            {
                NoteMonCall($"  CONTEXT SWITCH FAILED - X5CPU={_loadedX5Cpu} -> {wantedX5Cpu}, "
                    + "wanted block has no P");
                return false;
            }
            // Log the WHOLE identity of the context, not just P. MEASURED on LED-FORTRAN: a fault
            // arrived carrying the SWAPPER's registers (B=0x08024278 R=0x08024300) while its
            // capability came from the DOMAIN's process segment (PS=10, CED=0). Either that mix is
            // real and expected, or a switch is moving some state and not the rest - and P alone
            // cannot tell those apart. PS is the one that selects the capability table, so it is
            // the field that decides which domain's segments the running code can see.
            NoteMonCall($"  CONTEXT SWITCH X5CPU={_loadedX5Cpu} -> {wantedX5Cpu} "
                + $"(P=0x{cpu.regs.PC:X8} PS={cpu.Registers.PS} CED={cpu.Registers.CED} "
                + $"B=0x{cpu.regs.B:X8} R=0x{cpu.regs.R:X8} DITBASE=0x{cpu.regs.DITBASE:X8})");
            SwapPendingCallState(ownedLoaded, wantedX5Cpu);
            _loadedX5Cpu = wantedX5Cpu;
            servicer.TrapProcessX5Cpu = wantedX5Cpu; // keep the servicer's view in step - see NoteLoadedProcess
            return true;
        }

        /// <summary>See <see cref="INd500ProcessHost.TryLoadNamedProcess"/>.</summary>
        public bool TryLoadNamedProcess(ushort processNumber)
        {
            if (_loadedX5Cpu < 0 || (_loadedX5Cpu == processNumber && OwnsProcess(processNumber)))
                return true;
            if ((cpu.StopMode & StopMode.WAIT) == 0)
            {
                // The CPU thread is executing the other process; its registers cannot be swapped
                // from this thread. Say so loudly - the copy that follows uses the wrong mapping.
                NoteMonCall($"  NAMED-PROCESS COPY: message names X5CPU={processNumber} while X5CPU={_loadedX5Cpu} "
                    + "is RUNNING - cannot switch, the copy goes through the running process's mapping");
                return false;
            }
            // LOADED FOR ITS ADDRESS MAPPING ONLY - IT MUST NOT EXECUTE.
            //
            // The context load arms the CPU (StartProcessFromContextBlock ends with
            // stopMode = NONE, which is right for a start or a restart). Here the process is
            // parked, waiting for the answer to its monitor call, and SINTRAN only wants to
            // read or write its memory (DMEMRD/DMEMWR, which do NEWCNTXT first, 015336). Left
            // armed, the run thread executed it from its saved P with no answer applied.
            // MEASURED 12-OCT-2026: "CONTEXT SWITCH X5CPU=0 -> 1" with no RESTART after it,
            // then "MSG-RESCUE MON 144B: ActiveProcessMessageAddress was 0" 2256 instructions
            // later, and SINTRAN's "Fatal internal system error". It needs a second process
            // to happen, because with one user the loaded process is the named one.
            // (The load itself no longer arms the CPU, run: false. The stop mode
            // is still put back: it may hold more than WAIT.)
            StopMode parkedAs = cpu.StopMode;
            bool loaded = SwitchToProcessIfNeeded(processNumber);
            cpu.SetStopMode(parkedAs);
            return loaded;
        }

        /// <summary>See <see cref="INd500ProcessHost.IsLoadedProcess"/>.</summary>
        public bool IsLoadedProcess(ushort processNumber)
            => _loadedX5Cpu < 0 || (_loadedX5Cpu == processNumber && OwnsProcess(processNumber));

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
        /// The MSG_CONMC_33/4/5 write-back loop [V]: plain 32-bit writes into
        /// process (virtual) memory at the mask-selected parameter addresses.
        /// Shared by the 24B and 26B restarts (which differ only in the copy
        /// that follows - in microcode order, see R2-7).
        /// </summary>
        /// <summary>
        /// D4 diagnostic trail of the swapper's monitor-call exchange with SINTRAN: what it asked
        /// (MON number, parameter addresses + values) and what SINTRAN wrote back. The swapper gets
        /// its RIOM source pointer this way, so a missing or zero write-back is directly visible.
        /// </summary>
        public readonly System.Collections.Generic.List<string> MonCallLog =
            new System.Collections.Generic.List<string>();

        // ─────────────────────────────────────────────────────────────────────
        // THE MON ROUND-TRIP COUNTERS - "did the call actually cross the bus?"
        //
        // THE PROJECT GOAL is real programs answered by REAL SINTRAN on the ND-100 over the
        // bus/octobus. Terminal output alone does NOT prove that: our C# SintranEmulation layer
        // produces output that looks identical (2026-08-24, CPU-STAT). These three counters are
        // the cheap programmatic discriminator a harness asserts on:
        //
        //   * a MON call the process made and we FORWARDED  -> MonitorCallStopsForwarded
        //   * SINTRAN's 24B 3MONCO answer that came BACK    -> MonitorCallRestarts
        //   * SINTRAN's 26B 3WMONCO answer that came BACK   -> WaitMonitorCallRestarts
        //
        // Console output present with RealSintranMonRoundTrips == 0 means the C# layer answered
        // (cross-check EmulatedMonPathMarker.Count, which counts that layer directly) - the run
        // does NOT count and the test must FAIL. Stops without restarts is the other real
        // outcome: SINTRAN was asked and never answered, which names a live blocker.
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>MON calls this bridge handed to the servicer (STOPR=1/MOCALL stop written and
        /// answered in place). One per segment-31 CALLG the process executed and we forwarded.</summary>
        public int MonitorCallStopsForwarded { get; private set; }

        /// <summary>24B 3MONCO restarts ACCEPTED from the ND-100 - i.e. real SINTRAN answered a
        /// forwarded MON call and this bridge applied the answer to the parked process.</summary>
        public int MonitorCallRestarts { get; private set; }

        /// <summary>26B 3WMONCO (wait-variant) restarts ACCEPTED from the ND-100.</summary>
        public int WaitMonitorCallRestarts { get; private set; }

        /// <summary>
        /// 26B answer copies whose write failed WITHOUT raising a trap. Each one left the process
        /// parked with no message back to SINTRAN; anything above zero is a defect.
        /// </summary>
        public int AnswerCopyFailuresWithoutTrap { get; private set; }

        // Set while OnWaitMonitorCallRestart runs the MSG_CONWR_1 copy, so OnUnhandledTrap can
        // tell a fault raised by the copy (restart at P, no instruction running) from one raised
        // by an instruction (restart at P1). _answerCopyTrapped says the copy's fault was posted.
        private bool _answerCopyInProgress;
        private bool _answerCopyTrapped;

        /// <summary>Total answers that came back over the bus from the ND-100. THIS is the number
        /// a real-SINTRAN harness asserts is greater than zero.</summary>
        public int RealSintranMonRoundTrips => MonitorCallRestarts + WaitMonitorCallRestarts;

        /// <summary>One-line summary for a transcript, so a capture always records which MON path
        /// produced it rather than leaving the reader to guess.</summary>
        public string MonPathReport()
        {
            return $"[MON PATH] forwarded={MonitorCallStopsForwarded} " +
                   $"3MONCO={MonitorCallRestarts} 3WMONCO={WaitMonitorCallRestarts} " +
                   $"realRoundTrips={RealSintranMonRoundTrips} " +
                   $"answeredByCsharpEmulation={Sintran.EmulatedMonPathMarker.Count}";
        }

        /// <summary>
        /// How many MON-call lines to keep. This is a RING, not a first-N cap, and the
        /// difference is the whole point: the cap this replaced was `MonCallLog.Count &lt; 64`,
        /// which filled during PLACE-DOMAIN and so held nothing at all from the RUN that
        /// actually failed. A write-back fault during RUN went unrecorded because the log had
        /// been full for thousands of messages - the same trap the message log already had to
        /// be converted away from. Keep the NEWEST lines; the failure is at the end.
        /// </summary>
        private const int MonCallLogMax = 400;

        /// <summary>
        /// Append one MON-call line, dropping the oldest when full. Every MonCallLog.Add in
        /// this file goes through here so no site can reintroduce a first-N cap.
        /// </summary>
        // FREEZE-AT-THE-EVENT. MonCallLog is a RING, so after a long run it holds the TAIL. That
        // is the wrong end for this question: MEASURED 2026-08-25, the run-phase dump opens with
        // the 0x437 cascade ALREADY under way, because the onset scrolled out thousands of
        // messages earlier. A ring cannot show an event it has already passed.
        //
        // With ND500_FREEZE_MONLOG_ON_ERR=1 the ring stops evicting a short while after the FIRST
        // "illegal monitor call number" answer, so the trail holds the RUN-UP to the first failure
        // instead of the aftermath of the hundredth. Off by default: the tail is what every other
        // diagnostic in here expects.
        private bool _monLogFrozen;
        private int _monLogFreezeCountdown = -1;   // -1 = not armed

        /// <summary>Arm the freeze on the first answer that reports 1013B (illegal MON number).</summary>
        private void ArmMonLogFreeze(uint funcv, bool kFlag)
        {
            if (_monLogFrozen || _monLogFreezeCountdown >= 0)
                return;                                  // already armed or already frozen
            if (!kFlag || funcv != 0x20B)
                return;                                  // 0x20B = 1013B, illegal monitor call number
            if (Environment.GetEnvironmentVariable("ND500_FREEZE_MONLOG_ON_ERR") != "1")
                return;
            // Keep recording a little past the event so the answer AND the next call are visible.
            _monLogFreezeCountdown = 24;
            MonCallLog.Add("  *** FREEZE ARMED: first 1013B answer seen - ring stops evicting ***");
        }

        // ── THE UNCAPPED MON TRAIL ─────────────────────────────────────────────
        // MonCallLog is a 400-entry RING. In a run that services a thousand page faults it
        // holds only the last fraction of a percent, so "the MON exchange" as printed at a
        // gate is a tail, not a record - the same first-N/last-N trap that has cost this
        // investigation repeatedly. When ND500_MONLOG names a path, EVERY line is also
        // streamed there with a sequence number, so the full call/answer history survives.
        // The ring stays as-is for the in-test dump; this is additive.
        private System.IO.StreamWriter _monLogFile;
        private long _monLogSeq;
        private int _monLogSinceFlush;

        /// <summary>Opens the uncapped MON trail if ND500_MONLOG names a path. Idempotent.</summary>
        /// <param name="suffix">
        /// Put in front of the file extension when not empty. Each ND-5000 CPU has a bridge of
        /// its own, and two bridges cannot write one file: a station passes its number, so
        /// "mon.log" becomes "mon.st56.log" for station 070B.
        /// </param>
        /// <remarks>
        /// ND500_MONLOG_AUTOFLUSH=1 writes every line through at once, for a run that is
        /// stopped from outside and would otherwise lose up to 511 lines.
        /// </remarks>
        public void OpenMonLogFromEnvironment(string suffix = "")
        {
            if (_monLogFile != null) return;
            string path = Environment.GetEnvironmentVariable("ND500_MONLOG");
            if (string.IsNullOrWhiteSpace(path)) return;
            if (!string.IsNullOrEmpty(suffix))
                path = System.IO.Path.ChangeExtension(path, null) + "." + suffix + System.IO.Path.GetExtension(path);
            string autoFlush = Environment.GetEnvironmentVariable("ND500_MONLOG_AUTOFLUSH");
            try
            {
                _monLogFile = new System.IO.StreamWriter(path, false)
                {
                    AutoFlush = !string.IsNullOrEmpty(autoFlush) && autoFlush != "0"
                };
                _monLogFile.WriteLine("# ND-500 MON trail - every call and every answer, uncapped");
            }
            catch (System.IO.IOException) { _monLogFile = null; }
            catch (UnauthorizedAccessException) { _monLogFile = null; }
        }

        /// <summary>Flushes the uncapped MON trail. Safe when it was never opened.</summary>
        public void FlushMonLog()
        {
            if (_monLogFile == null) return;
            try { _monLogFile.Flush(); } catch (System.IO.IOException) { }
        }
        // A1 monitor-call cost accounting - see the COST stamp in the MON trail builder.
        // The clock starts with the bridge, so the first stop's baseline is bridge construction;
        // that is why the first line prints "(first stop - no baseline)" instead of a delta.
        private readonly System.Diagnostics.Stopwatch _monCostClock = System.Diagnostics.Stopwatch.StartNew();
        private ulong _monCostLastNd100Instrs;
        private long _monCostLastHostMs;
        private bool _monCostPrimed;

        // A1's VERIFY, which the per-stop stamp alone does not satisfy: "a printed table
        // call# / MON number / ND-100 instrs / host ms, plus a stated instructions-per-host-second
        // rate for the run". The stamps are scattered through a multi-megabyte trail, so reading
        // the distribution out of them means grepping and re-deriving by hand - which is exactly
        // how the run333 "cost halved" misread happened (the log was doubled and the raw counts
        // were read straight off it). A summary the harness prints ITSELF cannot be miscounted
        // that way, and it states the rate rather than leaving it to arithmetic afterwards.
        private readonly System.Collections.Generic.List<ushort> _monCostMon = new System.Collections.Generic.List<ushort>();
        private readonly System.Collections.Generic.List<ulong> _monCostInstrs = new System.Collections.Generic.List<ulong>();
        private readonly System.Collections.Generic.List<long> _monCostMs = new System.Collections.Generic.List<long>();

        /// <summary>
        /// Render the A1 cost table: one row per forwarded monitor-call stop, then totals and the
        /// run's instructions-per-host-second rate.
        /// </summary>
        /// <returns>
        /// A multi-line block, or a line saying no costed stops were recorded.
        /// </returns>
        /// <remarks>
        /// The first stop has no baseline (the clock starts with the bridge), so it is excluded
        /// from the table rather than reported as a delta from bridge construction.
        /// The MEDIAN is printed beside the mean because this distribution is not symmetric -
        /// measured on run332, 52 of 65 stops sat at ~16.243M while 11 sat at ~8.12M, and a mean
        /// alone hides that it is two clusters rather than a spread.
        /// </remarks>
        public string MonitorCallCostTable()
        {
            if (_monCostInstrs.Count == 0)
                return "  A1 cost table: no costed monitor-call stops recorded this run.";

            var sb = new System.Text.StringBuilder();
            sb.Append("  A1 MONITOR-CALL COST - one row per forwarded stop, cost is since the PREVIOUS stop")
              .Append(System.Environment.NewLine);
            sb.Append("    call#   MON      nd100Instrs      hostMs").Append(System.Environment.NewLine);

            ulong totInstr = 0;
            long totMs = 0;
            for (int i = 0; i < _monCostInstrs.Count; i++)
            {
                totInstr += _monCostInstrs[i];
                totMs += _monCostMs[i];
                sb.Append(string.Format("    {0,-6} {1,-7} {2,14} {3,11}",
                        i + 1,
                        System.Convert.ToString(_monCostMon[i], 8) + "B",
                        _monCostInstrs[i],
                        _monCostMs[i]))
                  .Append(System.Environment.NewLine);
            }

            var sorted = new System.Collections.Generic.List<ulong>(_monCostInstrs);
            sorted.Sort();
            ulong median = sorted[sorted.Count / 2];

            sb.Append(string.Format("    TOTAL  {0} stop(s)  {1} instrs  {2} ms",
                    _monCostInstrs.Count, totInstr, totMs))
              .Append(System.Environment.NewLine);
            sb.Append(string.Format("    mean {0} instrs/stop, median {1} instrs/stop, mean {2} ms/stop",
                    totInstr / (ulong)_monCostInstrs.Count,
                    median,
                    totMs / _monCostInstrs.Count))
              .Append(System.Environment.NewLine);
            sb.Append(totMs > 0
                    ? string.Format("    RATE {0} ND-100 instructions per host second",
                        (long)(totInstr / (ulong)System.Math.Max(1L, totMs) * 1000UL))
                    : "    RATE (no host time elapsed - cannot state a rate)");
            return sb.ToString();
        }

        private void NoteMonCall(string line)
        {
            // STREAM FIRST, and deliberately BEFORE the freeze/ring logic: the file is
            // meant to be the complete record, so neither the freeze latch nor the ring
            // eviction may censor it.
            if (_monLogFile != null)
            {
                try
                {
                    // TWO NUMBERS ON PURPOSE: #n is this trail's own count (stable across runs,
                    // easy to cite) and [n] is the SHARED sequence that orders this line against
                    // the MPM trace, the frame log and the trap records. Keeping both means the
                    // citations already written down do not stop meaning what they meant.
                    _monLogFile.WriteLine($"#{++_monLogSeq,-7} [{Nd500EventClock.Next()}] {line}");
                    if (++_monLogSinceFlush >= 512) { _monLogSinceFlush = 0; _monLogFile.Flush(); }
                }
                catch (System.IO.IOException) { }
            }
            if (_monLogFrozen)
                return;
            if (_monLogFreezeCountdown >= 0 && --_monLogFreezeCountdown < 0)
            {
                MonCallLog.Add("  *** FREEZE: trail held at the first failure ***");
                _monLogFrozen = true;
                return;
            }
            if (MonCallLog.Count >= MonCallLogMax)
                MonCallLog.RemoveAt(0);
            MonCallLog.Add(line);
            MonCallLogTotal++;
        }

        /// <summary>
        /// Lines ever added to <see cref="MonCallLog"/>, never decremented. The ring evicts from the
        /// front, so an index into it is not a position in time; a watcher that wants "every line
        /// since I last looked" keeps this count and reads the ring's last (Total - seen) entries.
        /// </summary>
        public long MonCallLogTotal { get; private set; }

        // ─────────────────────────────────────────────────────────────────────
        // THE SWAPPER'S WORK-ORDER CELLS
        //
        // SWAPPER-K01's dispatch function code arrives as the OUT result of its MON 377B
        // SUB-FUNCTION 1 call, lands in DSEG 0x240B0, and is then copied to 0x240B8 which is the
        // index the 29-entry jumpg dispatches on. PROVEN, swapper-k01-handlers.md sec 2.1:
        //
        //     1000101171  w1 := $1000440260      ; w1 := [0x240B0]  (sub-fn-1 result)
        //     1000101177  w1 =: $1000440270      ; [0x240B8] := w1  (dispatch index)
        //
        // Octal->hex check: 0o440260 = 4*32768 + 4*4096 + 128 + 48 = 147632 = 0x240B0, and
        // 0o440270 = 147640 = 0x240B8. PSEG/DSEG virtual base is 0x08000000, hence the constants.
        //
        // WHY BOTH: 0x240B0 is what SINTRAN writes; 0x240B8 is what the swapper actually
        // dispatches on. If they ever disagree, the copy at 1000101177 did not happen when we
        // assumed - and that difference is invisible if only one is logged.
        //
        // VALID RANGE is 0 <= fn <= 0o34 (28). Anything larger is not a function code at all.
        // Values already seen there are swapper-internal ERROR codes arriving via ifkret:
        //   0x437 = 0o2067 = worker "segment id out of range" [V swapper-k01-handlers.md sec 4]
        //   0x217 = 0o1027 = adjacent to idx-10's documented 0o1030/0o1031 bad-state codes [OPEN]
        private const uint SwapperFnCellVirtual = 0x080240B0;   // 0o440260, SINTRAN writes here
        private const uint SwapperDispatchCellVirtual = 0x080240B8; // 0o440270, jumpg indexes on this

        /// <summary>
        /// Append the swapper's work-order cells to a log line.
        /// <para>
        /// Uses the INSPECTION translate/read path, never <c>ReadVirtualMemory32</c>: a diagnostic
        /// must not be able to raise a page fault and change the run it is measuring. An operand
        /// that will not translate prints "unmapped" rather than throwing - and "unmapped" is
        /// itself information, because these cells only mean anything while the SWAPPER (process 0)
        /// is the mapped process. Read them while the domain is mapped and you are reading the
        /// DOMAIN's memory at that address, which is a different thing entirely.
        /// </para>
        /// </summary>
        /// <param name="msgByteAddress">The message these cells belong with, or 0 when not known.
        /// X5CPU comes from the MESSAGE, not from <c>regs.CED</c> - CED is the current execution
        /// DOMAIN and X5CPU is the PROCESS number, and conflating them would mislabel every line
        /// the moment the two diverge.</param>
        // ─────────────────────────────────────────────────────────────────────
        // TABLE A - the swapper's per-segment descriptor array.
        //
        // WHY. CPU-STAT faults at its entry, SINTRAN activates the swapper, the swapper dispatches
        // idx 10 (MSWPFAULT - seen as DISP@0x240B8 = 0x0A) and that worker returns 0o2067 and stops.
        // idx 10 does NO paging; the page-in lives in idx 8/9, which are therefore never invoked, so
        // PST entry 11 is never written and the domain never resumes. MEASURED 2026-08-25.
        //
        // CARVED (worker 1000042045, decoded instruction by instruction): 0o2067 at 1000042275
        // requires ALL THREE of
        //   (a) Table-A halfword at +0o14 == 0,
        //   (b) Table-A byte at +5 has bit 0o100 (0x40) SET,
        //   (c) the request record's halfword at +0o14 != 0o31.
        // (a)+(b) together mean "descriptor flagged in use, but its +0o14 word was never filled in"
        // - a half-built entry, which is the shape an unmapped segment would leave.
        //
        // NOT the 0o15/0o16 state field: those literals are OCTAL (13/14 decimal), they are the
        // REJECTED states rather than the expected ones, and that arm emits 0o1030, not 0o2067.
        // Also note 0o2067 has NINE emitters across the PSEG, so the value alone never identifies
        // this worker - DISP@0x240B8 = 0x0A is what attributes it.
        //
        // Base $1000700000 = 0x08038000; stride 0o144 = 100 DECIMAL bytes.
        // Reads go through the inspection path so this can never fault - it runs while a fault is
        // already being handled.
        private const uint TableABase = 0x08038000;
        private const uint TableAStride = 100;   // 0o144

        private void AppendTableAState(System.Text.StringBuilder sb)
        {
            // THE ID-RANGE BOUND. Seven of the nine 0o2067 emitters are the SAME guard: low $7,
            // high [$1000224124]. Octal->hex by the same mapping that gives $1000700000 = 0x08038000:
            //   0o1000224124 = 134217728 + 65536 + 8192 + 2048 + 64 + 16 + 4 = 134293588 = 0x08012854
            // Printing the bound turns "is the segment id in range" from a guess into a comparison.
            if (TryReadInspect(0x08012854, out uint bound))
                sb.Append($" | ID-BOUND[0x08012854]=0x{bound:X8}");
            else
                sb.Append(" | ID-BOUND=unmapped");
            sb.Append(" | TABLE-A id:+0o14/+5/+0o136/+0o142");
            bool any = false;
            // 2026-09-08: the fn-30B message's id is hw 8 of the RIOM record = 0x3B = 59 (both
            // rounds), so a 16-slot scan never showed the slot the worker actually tests. Scan 64.
            for (uint id = 0; id < 64; id++)
            {
                uint rec = TableABase + id * TableAStride;
                if (!TryReadInspect(rec + 12, out uint w12) || !TryReadInspect(rec + 4, out uint w4))
                    continue;
                // Big-endian: the halfword AT +0o14 is the HIGH half of the word at +12; the byte
                // AT +5 is the second byte of the word at +4.
                uint hw14 = (w12 >> 16) & 0xFFFF;
                uint by5 = (w4 >> 16) & 0xFF;
                bool inUse = (by5 & 0x40) != 0;
                if (hw14 == 0 && !inUse) continue;   // empty slot - say nothing about it
                any = true;
                // +0o136 (94) and +0o142 (98) are the ONLY non-range 0o2067 test in the reachable
                // set - site 1000006231 in idx 24. RE-CARVED 2026-09-08 (the earlier "== 0 AND"
                // reading was wrong):
                //   1000006213 h4 := r3.(136); w test r4; if >< go $11   -> +0o136 != 0 : 0o2067
                //   1000006222 h4 := r3.(142); w test r4; if =  go $7    -> +0o142 == 0 : continue
                //   1000006231 w1 := $2067                               -> +0o142 != 0 : 0o2067
                // so the slot must be EMPTY in both halfwords; either one set means "already in
                // use" and the worker refuses it. Both sit inside the 100-byte record.
                TryReadInspect(rec + 92, out uint w92);
                TryReadInspect(rec + 96, out uint w96);
                uint hw136 = (w92 >> 16) & 0xFFFF;   // halfword AT +0o136 = +94: high half of word at 92
                uint hw142 = w96 & 0xFFFF;           // halfword AT +0o142 = +98: low half of word at 96
                sb.Append($" {id}:{hw14:X4}/{by5:X2}/{hw136:X4}/{hw142:X4}");
                if (hw136 != 0 || hw142 != 0) sb.Append("(!SITE-B)");   // the 1000006231 condition: slot not empty
                if (hw14 == 0 && inUse) sb.Append("(!HALF-BUILT)");   // (a) and (b) both hold
            }
            if (!any) sb.Append(" (none readable)");
        }

        /// <summary>Non-faulting virtual read for diagnostics; false when nothing is mapped there.</summary>
        /// <summary>
        /// Snapshot the capability tables AT a page fault, exactly once per run.
        /// </summary>
        /// <remarks>
        /// Deliberately taken here and not at a stage boundary: a dump run after the
        /// program stops describes whatever domain is current THEN, which measured
        /// 2026-08-25 as a different capability for the same segment than the fault saw.
        /// </remarks>
        private string DumpCapsOnce(CpuND500 c)
        {
            _capsDumpedAtFirstFault = true;
            try
            {
                // Uses the (char)10 overload on purpose: the dump separates lines with a
                // bare LF, and spelling that as a two-character escape in this file has
                // already been mangled into a real line break twice.
                return " | CAPS-AT-FAULT: " + c.DumpCapabilityTables().Replace((char)10, ' ');
            }
            catch (System.Exception ex)
            {
                // A diagnostic must never turn a measurable failure into a crash.
                return " | CAPS-AT-FAULT: unavailable (" + ex.GetType().Name + ")";
            }
        }

        /// <summary>The twelve words B+0x00..B+0x2C as " | LOCALS@B: +00=... +04=...". See the call site.</summary>
        private string LocalsAtB(uint b)
        {
            // B=0 before the program has set up its frame (a fault at the entry point): nothing to
            // show, and reading address 0 is the Address Zero condition.
            if (b == 0) return " | LOCALS@B: (B=0)";
            var sb = new System.Text.StringBuilder(" | LOCALS@B:", 200);
            for (uint off = 0; off <= 0x2C; off += 4)
            {
                sb.Append(" +").Append(off.ToString("X2")).Append('=');
                if (TryReadInspect(b + off, out uint v)) sb.Append(v.ToString("X8"));
                else sb.Append('?');
            }
            return sb.ToString();
        }

        private bool TryReadInspect(uint virtualAddress, out uint value)
        {
            value = 0;
            try
            {
                if (!cpu.TryTranslateDataForInspection(virtualAddress, out uint physical)) return false;
                value = cpu.ReadPhysicalWord32ForInspection(physical);
                return true;
            }
            catch { return false; }
        }

        private void AppendSwapperFnCells(System.Text.StringBuilder sb, uint msgByteAddress)
        {
            if (msgByteAddress != 0)
                sb.Append(" | X5CPU=").Append(servicer.Messages.ReadMessageX5Cpu(msgByteAddress));
            else
                sb.Append(" | X5CPU=?");
            AppendOneCell(sb, " FN@0x240B0=", SwapperFnCellVirtual);
            AppendOneCell(sb, " DISP@0x240B8=", SwapperDispatchCellVirtual);
            // idx-24 (create/define segment descriptor) SWMSG params, valid ONLY when FN/DISP = 0x18
            // [Ronny 2026-09-12: is a psn14 descriptor reset delivered at connect?]. The relayed param
            // block is at 0x080240BC; the installer (1000006134) reads PSN = halfword @ +0o20 (0x240CC),
            // word0/size = word @ +0o22 (0x240CE), STATE = halfword @ +0o36 (0x240DA). PSN/STATE are the
            // HIGH halfword of their 32-bit read (big-endian). So on a FN=0x18 restart these say WHICH
            // PSN the create is for and the size it would install (word0=0 = growable reset for a 0-page
            // output; 0x80 = still stale). Noise on non-24 restarts - filter to FN@0x240B0=0x18 lines.
            // DECODED via the canonical SintranSwmsgDecode (2026-09-14): PSN and STATE are the
            // BIG-ENDIAN halfword = HIGH 16 bits of the 32-bit read. The old code printed the whole
            // 32-bit word and flagged it (!OUT-OF-RANGE) - that mislabelled garbage read as "STATE is
            // unreadable" for a week. Trust these ONLY on FN@0x240B0=0x18 lines (the record holds the
            // relayed idx-24 install params only then; other restarts show stale bytes). Decode-only.
            AppendDecodedPsnCell(sb, " idx24.PSN@0x240CC=", 0x080240CCu);
            AppendOneCell(sb, " idx24.word0@0x240CE=", 0x080240CEu);
            AppendDecodedStateCell(sb, " idx24.STATE@0x240DA=", 0x080240DAu);
            AppendSegmentDescriptor(sb);
        }

        // ND500_SEGDESC_PSN=<decimal psn>: parsed once; -1 = off.
        private static readonly int SegDescPsn = ParseSegDescPsn();

        private static int ParseSegDescPsn()
        {
            string e = Environment.GetEnvironmentVariable("ND500_SEGDESC_PSN");
            return int.TryParse(e, out int p) && p >= 0 && p < 4096 ? p : -1;
        }

        /// <summary>
        /// Opt-in (ND500_SEGDESC_PSN): append the swapper's 100-byte descriptor for one physical
        /// segment - 25 words at 0x08038000 + psn*100 (swapper `by3 laddr $1000700000+` with
        /// index psn*0o144, 1000042205-1000042214).
        /// </summary>
        /// <remarks>
        /// Added 2026-09-19 for LINKER-B01 (T1.8). LINKER's segment 1 is its output file A:DOM
        /// (SINTRAN: "Original read write data expandable", 0 pages). Its heap-grow loop reads a
        /// never-written page, and the swapper answers 22B. The fork that decides it is in this
        /// descriptor: STATE = getbf r.4 bits (1000042437), byte 5 flags (1000043114), and byte 24B
        /// bit 1 at 1000021533 - clear sends a read to the file-index lookup (a hole -> 22B), set
        /// takes the per-page bitmap path that looks like allocate-on-touch. Printed on every swapper
        /// restart so the value can be followed from the define-segment message onward. Only
        /// meaningful while the swapper is the mapped process (it is, on a RESTART line).
        /// </remarks>
        // ND500_SWAPDUMP=<hex va>:<hex bytes> and ND500_PHYSDUMP=<hex pa>:<hex bytes>: one region each,
        // parsed once; length 0 = off.
        private static readonly (uint Addr, uint Len) SwapDump = ParseDumpSpec("ND500_SWAPDUMP");
        private static readonly (uint Addr, uint Len) PhysDump = ParseDumpSpec("ND500_PHYSDUMP");

        private static (uint, uint) ParseDumpSpec(string name)
        {
            string e = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrWhiteSpace(e)) return (0, 0);
            int colon = e.IndexOf(':');
            if (colon <= 0) return (0, 0);
            var hex = System.Globalization.NumberStyles.HexNumber;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (!uint.TryParse(e.Substring(0, colon).Trim().Replace("0x", "").Replace("0X", ""), hex, inv, out uint a)) return (0, 0);
            if (!uint.TryParse(e.Substring(colon + 1).Trim().Replace("0x", "").Replace("0X", ""), hex, inv, out uint n)) return (0, 0);
            return (a, n > 0x400 ? 0x400u : n);
        }

        /// <summary>
        /// Opt-in region dumps on the swapper RESTART line: ND500_SWAPDUMP (swapper-virtual, read
        /// through the inspection translation) and ND500_PHYSDUMP (ND-500 physical).
        /// </summary>
        /// <remarks>
        /// Added 2026-09-19 for LINKER-B01 (T1.8). For page 5 of LINKER's output file the swapper
        /// holds two records that disagree: its cached file-index block (0x080137A8, read at
        /// 1000014131) says 0 = hole, while the table 1000020324 reads by DMOF (frame 0xF64) says
        /// 0x0CC5. Dumping both at the fault shows whether the cached block is stale after the
        /// LALLOPAGE for page 4.
        /// </remarks>
        private void AppendRegionDumps(System.Text.StringBuilder sb)
        {
            if (SwapDump.Len > 0)
            {
                sb.Append($" | SWAPDUMP @0x{SwapDump.Addr:X8}:");
                for (uint off = 0; off < SwapDump.Len; off += 4)
                {
                    sb.Append(' ');
                    if (TryReadInspect(SwapDump.Addr + off, out uint v)) sb.Append(v.ToString("X8"));
                    else sb.Append('?');
                }
            }
            if (PhysDump.Len > 0)
            {
                sb.Append($" | PHYSDUMP @0x{PhysDump.Addr:X8}:");
                for (uint off = 0; off < PhysDump.Len; off += 4)
                {
                    sb.Append(' ');
                    try { sb.Append(cpu.ReadPhysicalWord32ForInspection(PhysDump.Addr + off).ToString("X8")); }
                    catch { sb.Append('?'); }
                }
            }
        }

        private void AppendSegmentDescriptor(System.Text.StringBuilder sb)
        {
            AppendRegionDumps(sb);
            if (SegDescPsn < 0) return;
            uint baseVa = 0x08038000u + (uint)SegDescPsn * 100u;
            sb.Append($" | SEGDESC psn={SegDescPsn} @0x{baseVa:X8}:");
            for (uint off = 0; off < 100; off += 4)
            {
                sb.Append(' ');
                if (TryReadInspect(baseVa + off, out uint v)) sb.Append(v.ToString("X8"));
                else sb.Append('?');
            }
        }

        // Read the big-endian PSN halfword (HIGH 16 bits of the 32-bit read) and print it as a PSN.
        // Decode-only; see Sintran/SintranSwmsgDecode.cs.
        private void AppendDecodedPsnCell(System.Text.StringBuilder sb, string label, uint virtualAddress)
        {
            sb.Append(label);
            if (cpu.TryTranslateDataForInspection(virtualAddress, out uint physical))
            {
                ushort psn = (ushort)((cpu.ReadPhysicalWord32ForInspection(physical) >> 16) & 0xFFFF);
                sb.Append($"0x{psn:X4}(PSN={psn})");
            }
            else
            {
                sb.Append("unmapped");
            }
        }

        // Read the big-endian STATE halfword and decode the 4-bit STATE nibble + grow-set membership
        // via the canonical SintranSwmsgDecode, so the harness prints the correctly-located, DECODED
        // STATE instead of a mislabelled 32-bit word. STATE=(word>>10)&0xF; the grow set is {8,9,10}
        // (post-indexed bi, counted from the left). Decode-only, no behaviour change.
        private void AppendDecodedStateCell(System.Text.StringBuilder sb, string label, uint virtualAddress)
        {
            sb.Append(label);
            if (cpu.TryTranslateDataForInspection(virtualAddress, out uint physical))
            {
                ushort stateWord = (ushort)((cpu.ReadPhysicalWord32ForInspection(physical) >> 16) & 0xFFFF);
                int state = RetroCore.CPU.ND500.Sintran.SintranSwmsgDecode.StateFromInstallWord(stateWord);
                bool grow = RetroCore.CPU.ND500.Sintran.SintranSwmsgDecode.IsGrowPermitted(state);
                sb.Append($"0x{stateWord:X4}(STATE={state} grow={grow})");
            }
            else
            {
                sb.Append("unmapped");
            }
        }

        private void AppendOneCell(System.Text.StringBuilder sb, string label, uint virtualAddress)
        {
            sb.Append(label);
            if (cpu.TryTranslateDataForInspection(virtualAddress, out uint physical))
            {
                uint v = cpu.ReadPhysicalWord32ForInspection(physical);
                sb.Append($"0x{v:X8}");
                // Flag out-of-range immediately: the whole point of this log is to separate
                // "a legal work order" from "an error code sitting in a function-code cell",
                // and 0..28 is the swapper's own bound (comp2 [0x240B8],$34 at 1000101303).
                if (v > 0x1C)
                    sb.Append("(!OUT-OF-RANGE)");
            }
            else
            {
                sb.Append("unmapped");
            }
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

        /// <summary>
        /// MON call from the running process: read the parameter values from
        /// CPU virtual memory at the operand addresses (32-bit each, matching
        /// the MOCALL record's VALUES array) and write+answer the MOCALL stop
        /// record. True = the CPU-side hook parks the CPU awaiting restart.
        /// </summary>
        /// <summary>
        /// Read ND-500 DATA memory a byte at a time through the MMU - see
        /// <see cref="INd500ProcessHost.TryReadDataBytes"/> for why this exists.
        /// </summary>
        /// <remarks>
        /// Translated PER BYTE on purpose. A monitor call's text buffer is an arbitrary byte
        /// range that may straddle a page boundary, and this whole chain of defects started with
        /// a structure that straddled one (the ENTT trap frame at trapFrameBase+216). Translating
        /// once for the range would work until the first buffer that crosses a page and then fail
        /// in a way that looks like a formatting bug. The buffers are at most 4000B bytes and
        /// there are tens of calls per run, so the cost is irrelevant next to being right.
        ///
        /// TryTranslateDataForInspection never traps and never throws: an untranslatable byte
        /// makes this return false and the servicer then leaves the message's buffer untouched,
        /// which is the same as the behaviour before this existed.
        ///
        /// ND-500 is BIG ENDIAN, so byte 0 of a word is the most significant.
        /// </remarks>
        /// <summary>
        /// The BYTES AT THE TRAPPING PC, so a trap says what the CPU was actually looking at.
        /// </summary>
        /// <remarks>
        /// A trap number plus an address names a place, not a cause. "TRAP 43B pc=0x08009D2E"
        /// was true, agreed with the machine's own "program address 1 116456B", and still left
        /// the question open, because dozens of instruction handlers raise 43B and the program
        /// bytes were never shown. Eight bytes BEFORE the PC are included as well: an
        /// instruction-sequence rule is about the instruction BEFORE this one, so a dump that
        /// starts at the PC cannot show the thing the rule is complaining about.
        ///
        /// Uses the data-side inspection translate, which never traps and never throws. Code
        /// and data share a segment here, but instruction memory has its own MMU side, so a
        /// miss is expected sometimes and is reported as a miss rather than as zeroes - a
        /// hole that reads as 00 bytes is exactly how a damaged read passes for a real one.
        /// </remarks>
        private string DumpCodeAt(uint pc)
        {
            const int before = 8;
            const int total = 24;
            uint start = pc >= before ? pc - before : 0;

            // INSTRUCTION SIDE, NOT DATA SIDE. The first version of this used the data-side
            // inspection translate and printed "(untranslatable)" for every single trap - a
            // clean, honest, useless result. The ND-500 has separate I and D MMU sides, so a
            // code address translated as data misses by design. TryTranslateForInspection takes
            // isInstruction and never traps or throws either way.
            var sb = new System.Text.StringBuilder(128);
            sb.Append($"CODE@0x{start:X8}:");
            int got = 0;
            for (int k = 0; k < total; k++)
            {
                uint va = start + (uint)k;
                // Mark the trapping PC itself so the preceding bytes are unmistakably prior.
                sb.Append(va == pc ? " >" : " ");
                if (cpu.TryTranslateForInspection(va, true, out uint pa))
                {
                    sb.Append(cpu.ReadPhysical8ForInspection(pa).ToString("X2"));
                    got++;
                }
                else
                {
                    // A HOLE IS PRINTED AS A HOLE. Filling it with 00 is how an unreadable
                    // byte passes for a real zero byte and a decode built on it looks sound.
                    sb.Append("??");
                }
            }
            if (got == 0) sb.Append("  (nothing translatable - the page is not resident)");
            return sb.ToString();
        }

        /// <summary>
        /// Resolves a physical segment number and offset through the attached CPU's physical
        /// segment table. See <see cref="INd500ProcessHost.TryResolvePhysicalSegment"/>.
        /// </summary>
        /// <param name="physicalSegment">Physical segment number from the message MSWMC field.</param>
        /// <param name="offsetInSegment">Byte offset inside that segment.</param>
        /// <param name="nd500PhysicalByteAddress">Resolved ND-500 physical byte address.</param>
        /// <returns>False when no CPU is attached or the table cannot answer.</returns>
        public bool TryResolvePhysicalSegment(uint physicalSegment, uint offsetInSegment,
            out uint nd500PhysicalByteAddress)
        {
            nd500PhysicalByteAddress = 0;
            var c = cpu;
            if (c == null)
                return false;
            return c.TryResolvePhysicalSegment(physicalSegment, offsetInSegment,
                out nd500PhysicalByteAddress);
        }

        public bool TryReadDataBytes(uint logicalAddress, byte[] destination, int count)
        {
            if (destination == null || count <= 0 || count > destination.Length) return false;
            for (int i = 0; i < count; i++)
            {
                uint va = logicalAddress + (uint)i;
                if (!cpu.TryTranslateDataForInspection(va & ~3u, out uint physical)) return false;
                uint word = cpu.ReadPhysicalWord32ForInspection(physical);
                int shift = 24 - (int)((va & 3u) * 8);
                destination[i] = (byte)((word >> shift) & 0xFF);
            }
            return true;
        }

        /// <summary>
        /// Write ND-500 DATA memory a byte at a time through the MMU - the mirror of
        /// TryReadDataBytes, for ND500 DMEMWR.
        /// </summary>
        /// <remarks>
        /// Translated PER BYTE for the same reason as the read: a buffer is an arbitrary byte
        /// range that may straddle a page, and translating once for the range works until the
        /// first buffer that crosses one.
        ///
        /// READ-MODIFY-WRITE per word, because the target range need not be word aligned and the
        /// bytes either side of it belong to the program. Writing whole words would silently
        /// destroy them.
        ///
        /// TryTranslateDataForInspection never traps and never throws, so an untranslatable byte
        /// returns false. NOTE the partial-write caveat: bytes already placed before the failing
        /// one stay written. The servicer answers 5ERANSWER on false, so SINTRAN sees the failure
        /// rather than a silent short write.
        ///
        /// ND-500 is BIG ENDIAN, so byte 0 of a word is the most significant.
        /// </remarks>
        public bool TryWriteDataBytes(uint logicalAddress, byte[] source, int count)
        {
            if (source == null || count <= 0 || count > source.Length) return false;
            for (int i = 0; i < count; i++)
            {
                uint va = logicalAddress + (uint)i;
                if (!cpu.TryTranslateDataForInspection(va & ~3u, out uint physical)) return false;
                uint word = cpu.ReadPhysicalWord32ForInspection(physical);
                int shift = 24 - (int)((va & 3u) * 8);
                word = (word & ~(0xFFu << shift)) | ((uint)source[i] << shift);
                cpu.WritePhysicalWord32ForInspection(physical, word);
            }
            return true;
        }

        /// <summary>
        /// The page fault of a DMEMRD (10B) or DMEMWR (11B) whose bytes did not all translate -
        /// see <see cref="INd500ProcessHost.TryFindDataFault"/>.
        /// </summary>
        /// <remarks>
        /// The two transfers above use the non-faulting inspection translate, which only says
        /// "no". To tell SINTRAN which page to bring in, the bytes are walked again with the
        /// walk every data access uses (CpuND500.TryFindDataPageFault runs
        /// TranslateVirtualAddress), and the fault context it records is composed into the MMS
        /// status word exactly as the trap sink above composes it for a trap stop (STATE bits
        /// 31-29 = 100 read / 101 write, low byte the MMWHERE code; no MMWHERE code = mms 0,
        /// psn 0, "not collected"). Port of nd100x db2b11b mfbus_find_nd500_data_fault.
        ///
        /// THE PROCESS STAYS AS IT WAS PARKED: the walk never raises a trap and never writes
        /// the trap latch, so P1 and the trap state are not touched. Only a page fault (46B) is
        /// reported; a protect violation or any other refusal returns false.
        /// </remarks>
        public bool TryFindDataFault(uint logicalAddress, int count, bool isWrite, out Nd500DataFault fault)
        {
            fault = default;
            if (count <= 0)
                return false;
            if (!cpu.TryFindDataPageFault(logicalAddress, count, isWrite,
                    out uint faultAddress, out uint where, out bool faultIsWrite, out ushort walkPsn))
                return false;

            uint mms = 0;
            ushort psn = 0;
            if (where != 0)
            {
                mms = (faultIsWrite ? 0xA0000000u : 0x80000000u) | where;
                psn = walkPsn;
            }
            fault = new Nd500DataFault(faultAddress, mms, psn);
            NoteMonCall($"  {(isWrite ? "DMEMWR" : "DMEMRD")} of {count} byte(s) at logical 0x{logicalAddress:X8}: "
                + $"page fault at 0x{faultAddress:X8} mms=0x{mms:X8} psn={psn} - reported to SINTRAN");
            return true;
        }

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
