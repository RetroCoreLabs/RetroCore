//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define DEBUG_DETAIL

using System;
using System.Collections.Generic;   // CopyLog diagnostic ring

namespace RetroCore.CPU.ND500.Servicer
{
    /// <summary>
    /// The shared ND-500 mailbox servicer — the C# replacement for the microcode's
    /// IDLE→ACTIVATE→MSG_LINK→MICFU-dispatch→MSG_END loop, consumed by BOTH
    /// doorbell generations through <see cref="IServicerHost"/>:
    ///  - ND500 3022/5015 (NDBusND500IF: MAR + CONTROL activate, level 12)
    ///  - ND-5000 Octobus/ACCP (OctobusND5000Station: X5ACT flag + kick, ident 40B/41B)
    ///
    /// S0 extraction: the engine below is NDBusND500IF.ProcessMailboxMessage moved
    /// verbatim (zero behavior change) — same reads, same writes, same answer rules.
    /// Architecture + phase plan: ND500-MICROCODE-INTEGRATION-ARCHITECTURE-2026-07-16.md.
    /// Microcode ground truth: E:\Dev\Ronny\ND5000UC\microcode\MAILBOX-MICROCODE-PSEUDOCODE.md.
    ///
    /// THREADING (architecture §3.2): this class is single-threaded by construction,
    /// like the microcode it replaces — one servicer + one CPU per instance, all
    /// calls on the servicer's (CPU's) thread. Cross-thread synchronization is the
    /// mailbox protocol itself (X5SEM/N5STA/doorbells), owned by the hosts.
    /// </summary>
    public sealed class Nd500MicrocodeServicer
    {
        private readonly IServicerHost host;

        /// <summary>The host this servicer talks to. Exposed so the CPU bridge can
        /// ask it for machine-configuration values the mailbox does not carry -
        /// notably the Physical Segment Table base, which SINTRAN patches into the
        /// control store (see <see cref="IServicerHost.TryGetPhysicalSegmentTableBase"/>).</summary>
        public IServicerHost Host => host;

        /// <summary>
        /// Microcode-generation semantics this servicer follows (§7.3: a property of
        /// the LOADED MICROCODE, not the bus — the live oracle runs a 5800 image
        /// behind an ND500 3022). S0 does not yet branch on it; the S1 MICFU
        /// dispatch table does.
        /// </summary>
        public Nd500Generation Generation { get; set; }

        /// <summary>
        /// The microprogram version halfword 3RMICV answers (message HW offset 7).
        /// Default 027232B = the version word of both live 5800 images (A/B revision
        /// listings + live trace). The 3022 host may later wire this from the loaded
        /// control store (csStore word 1 "last part" — exact part index not yet
        /// pinned, so it stays a property until it is).
        /// </summary>
        public ushort MicroVersion { get; set; } = 0x2E9A; // 027232B

        /// <summary>
        /// True once an OPERATOR set MicroVersion explicitly (via the "cpu config
        /// nd500_micro_version" key, Task #9). When true, the control-store-derived
        /// value (Task #16, DeriveCpuIdentityFromControlStore) must NOT overwrite it:
        /// precedence is operator config &gt; CS-derived &gt; constructor default.
        /// </summary>
        public bool MicroVersionExplicit { get; set; }

        /// <summary>
        /// The CPU-parameter halfword 3RMICV answers second (message HW offset 10B).
        /// Microcode-verified placement (015332-015334); the SOURCE on real hardware
        /// is srf[0o2015], which the microcode's CPU_READ fills at init (@017137) with the
        /// ACCP's answer to AIB command 3 - the packed model byte, e.g. 0x0038 for an
        /// ND-5800. (001741B, the CPUMOD08 @017243 constant, goes to srf[0o2014] instead.)
        /// Task #16 derives it from the loaded control store's word-7 model byte; this
        /// property remains the seam for the octobus/3022 hosts to set it.
        /// </summary>
        public ushort CpuParameter { get; set; }

        /// <summary>
        /// True once an OPERATOR set CpuParameter explicitly (Task #9); blocks the
        /// control-store-derived value (Task #16) from overwriting it. Same precedence
        /// rule as <see cref="MicroVersionExplicit"/>.
        /// </summary>
        public bool CpuParameterExplicit { get; set; }

        /// <summary>
        /// First register number of the last 21B (3WREG) register-image load, or null
        /// if none seen. ND500 generation only — see N5MicroFunction.RegisterWrite.
        /// </summary>
        public ushort? ProcessZeroFirstRegister { get; private set; }

        /// <summary>
        /// Raw register image captured by the last 21B (3WREG): regCount × 2 ND-100
        /// words exactly as read from the message's source address. Kept RAW because
        /// the per-register width/order (2 words per register, high halfword first)
        /// is INFERRED, not byte-proven — R1 interprets it when wiring CpuND500's
        /// process-0 startup context. Rare-path allocation (once per swapper load).
        /// </summary>
        public ushort[] ProcessZeroRegisterImage { get; private set; }

        /// <summary>
        /// What the last 3WREG did with the register block it was handed - the block address, the
        /// process it belonged to, and how many registers went in. A 3WREG that wrote nothing and
        /// one that filled the block look identical from outside, and which of the two happened
        /// decides whether a later start can read anything back.
        /// </summary>
        public string LastRegisterBlockWriteReport = "(no 3WREG seen yet)";

        /// <summary>
        /// One line per 3WREG the servicer has handled - the process it targeted, the register
        /// window, the ND-100 source address and the P value the image carries. Capped at 32.
        /// A single "last one wins" field cannot show whether SINTRAN sent one image or several,
        /// which is exactly the question when a start reads the wrong P.
        /// </summary>
        /// <summary>
        /// One line per accepted mailbox message, in arrival order, capped at 128. Fields match
        /// the microword load log's EV ACTIVATE lines so the two lanes can be diffed directly.
        /// </summary>
        public readonly System.Collections.Generic.List<string> MessageLog =
            new System.Collections.Generic.List<string>();

        public readonly System.Collections.Generic.List<string> RegisterWriteLog =
            new System.Collections.Generic.List<string>();

        /// <summary>
        /// DIAGNOSTIC (2026-07-19, D4 swapper-mapping): every 14B RESIWR (dest ND-500 byte
        /// address, byte count) in message order, so the harness can see exactly where the
        /// swapper PSEG/DSEG image was DMA'd into the ND-500 address space (= the MPM window
        /// offsets). Needed to build the CpuND500 MMU mapping (PST PFN = dest &gt;&gt; 11) that lets
        /// the swapper's logical PSEG fetch the loaded image instead of unmapped memory.
        /// </summary>
        public readonly System.Collections.Generic.List<(uint destNd500, uint nrbyt)> ResiwrLog =
            new System.Collections.Generic.List<(uint, uint)>();

        /// <summary>
        /// The CPU-side process runner (M1/R1): when set, start-class MICFUs are
        /// offered to it and, if taken, follow answer-at-stop semantics. Null =
        /// the pre-CPU immediate-answer placeholder (all pure-engine tests).
        /// </summary>
        public INd500ProcessHost ProcessHost { get; set; }

        /// <summary>
        /// The running process's activation message (answer-in-place target), or
        /// 0 when no process is active. Set when a ProcessHost takes a start;
        /// cleared by AnswerProcessStop. One message per process (MESSBUFF [X]).
        /// </summary>
        /// <summary>
        /// When true (the default), a micro-function this servicer cannot service THROWS
        /// instead of being answered 5ERANSWER and forgotten.
        /// </summary>
        /// <remarks>
        /// A silently-errored message is an emulation gap that hides itself: SINTRAN retries
        /// or degrades and the run appears to continue. Turn this off ONLY in a test that is
        /// deliberately exercising the error-answer path itself.
        /// </remarks>
        public bool StrictUnknownMessages { get; set; } = true;

        public uint ActiveProcessMessageAddress { get; private set; }

        /// <summary>
        /// Repoint the single "which message is the running process's" field, recording WHO
        /// moved it. From PLACE-DOMAIN onward two processes are live - the swapper at msgByte
        /// 0x0D30 and the domain at 0x0E30 - and a trap answered on the wrong one tells SINTRAN
        /// the wrong process faulted. Measured: the domain's second page fault landed on the
        /// SWAPPER's message, which is exactly why the console says "The Swapper stopped".
        /// MEASURED sequence (MICFU values below are HEX, as this log prints them - 0x13 is
        /// 23B 3START and 0x14 is 24B 3MONCO, NOT 13B/14B RESIRD/RESIWR):
        ///
        ///   #169 MICFU=0013 X5CPU=1  3START of the DOMAIN
        ///   #170 ACTIVE-MSG 0 -> 0x00420E30 (start-taken)
        ///   #171 TRAP-STOP -> 0x00420E30            correct, the domain's own message
        ///   #172 ACTIVE-MSG 0x00420E30 -> 0 (cleared by the answer)
        ///   #173 MICFU=0014 X5CPU=0  3MONCO restart for the SWAPPER
        ///   #174 ACTIVE-MSG 0 -> 0x00420D30 (restart-tail)
        ///   ...  the domain faults again and is reported on 0x00420D30
        ///
        /// Every step there is legitimate on its own. The defect is the SINGLE field: the
        /// swapper's restart rightly claims it, and the domain's next fault then has nowhere
        /// correct to go. Selecting by the faulting process rather than by "whoever moved this
        /// last" is the fix; this trail is what makes the wrong choice visible.
        /// </summary>
        private void SetActiveProcessMessage(uint value, string source)
        {
            if (ActiveProcessMessageAddress != value)
            {
                NoteMessage($"  ACTIVE-MSG 0x{ActiveProcessMessageAddress:X8} -> 0x{value:X8} ({source})");
            }
            ActiveProcessMessageAddress = value;

            // ...and record it PER PROCESS, keyed on the message's own X5CPU field.
            //
            // WHY HERE AND NOT AT THE 3START SITE ONLY (fixed 2026-08-25). A process's current
            // message moves whenever its CONTEXT does, and EVERY caller that moves it arrives
            // here: 3START takes a new activation message; a 3MONCO/3TRACO restart makes the
            // restart message the process's new answer-in-place target (MSG_CON10, see
            // TakeRestartTail); AnnounceSwapperAlive posts on the swapper's own message; and the
            // microword lane points us straight at srf[ADR_MESS] via SetActiveProcessMessageFromView.
            // Recording only at 3START pinned a process to the message it was FIRST started on for
            // ever, so the next stop after a restart was answered on a stale message - the restart
            // message itself then sat WAITING and was never answered.
            // Caught by Nd500CpuM2RestartTests.Restart_ThenNextMonStop_AnswersTheRestartMessage.
            //
            // value == 0 is the "cleared by the answer" case (SetActiveProcessMessage(0, "cleared")).
            // It must NOT erase the binding: surviving that clear is the entire point of the map.
            if (value != 0)
            {
                RememberProcessMessage(ReadMessageX5Cpu(value), value);
            }
        }

        /// <summary>
        /// Sets <see cref="ActiveProcessMessageAddress"/> from a Port-B VIEW offset - the microcode's
        /// <c>srf[ADR_MESS] = 0o2000</c> (e.g. 0x8D30) - converting to the host mailbox byte address via
        /// the same <c>ResolveMailboxLink</c> (base + offset) the chain walk uses.
        /// <para>
        /// Needed by the MICROWORD lane: there the microcode's IDLE poll claims the process's own start
        /// message, so the servicer's <c>ProcessChain</c> never records it and
        /// <see cref="ActiveProcessMessageAddress"/> stays 0 - a MON stop was then declined ("no active
        /// process message"). The CPU's <c>srf[ADR_MESS]</c> is the authoritative "which message am I
        /// running on", so the transport bridge points the answer at it before
        /// <see cref="AnswerMonitorCallStop"/>. The answer-in-place then targets the swapper's own
        /// message (STOPR/NUMPA/MCNO + N5STA:=ANSWER + doorbell). [2026-08-20 microword MON message-linkage]
        /// </para>
        /// </summary>
        public void SetActiveProcessMessageFromView(uint viewOffset)
        {
            SetActiveProcessMessage(host.ResolveMailboxLink(viewOffset), "mailbox-link");
        }

        /// <summary>
        /// Physical byte address of the START of the process context (register) block area, as
        /// SINTRAN patched it into control-store cell OFFSET (0o20), or 0 when unknown.
        /// </summary>
        /// <remarks>
        /// <para>
        /// ND-05.017.01 Appendix A.1 "Context block (Register block)": "A pointer to the start of
        /// the context block is patched in location OFFSET (address 20) in the microprogram when
        /// loading the control store. The physical address of the context (register) block can
        /// also be found by the command LIST-MEMORY-CONFIG in the ND5000 Monitor."  The same
        /// appendix gives the addressing: "The context block (register block) is 400B bytes. The
        /// first block is always dummy." and
        ///     Start_Of_Register_Block + 400B + Process_No*400B
        /// </para>
        /// <para>
        /// When this is 0 the SAMSON start falls back to the old placeholder formula, so nothing
        /// changes until the station supplies the patched value.
        /// </para>
        /// </remarks>
        public uint ContextBlockAreaBase { get; set; }

        /// <summary>Word offset of SWPFU (the swap-function the swapper reports back) inside the
        /// swapper message. 0o101 = 65 dec [V SYMBOLS/L07 SYMBOL-1-LIST: SWPFU=000101].</summary>
        private const uint SWPFU_WORD_OFFSET = 0x41; // 0o101

        /// <summary>Word offset of SWPSTAT inside the swapper message. 0o103 = 67 dec
        /// [V SYMBOLS\K03 N500-SYMBOLS: SWPST=000103, and L07 agrees].</summary>
        /// <remarks>
        /// This is the word SINTRAN uses to decide whether the swapper ANSWERED OK or FAILED.
        /// SWPDECODER (MP-P2-N500.NPL:135443) switches on SWPFU; SWPFU=1 selects LNEWSWAP, and
        /// LNEWSWAP does:
        ///     X:=SWMSG; *AAX SWPST; LDATX      % A:=SWMSG.SWPSTAT
        ///     IF A&gt;&lt;0 THEN                  % Error-answer from swapper?
        /// i.e. NON-ZERO means "error answer", and the error code is propagated to the process.
        /// Zero takes the "Ok answer from the swapper" branch.
        /// </remarks>
        private const uint SWPSTAT_WORD_OFFSET = 0x43; // 0o103

        /// <summary>DIAGNOSTIC: MON number of the most recent monitor-call stop we answered.
        /// 377B = N5SWAP, the swapper's own monitor call.</summary>
        public ushort LastAnswerMonNumber { get; private set; }

        /// <summary>DIAGNOSTIC: the SWPFU value left in the message when we answered the most
        /// recent MON stop. 0 = SWACTIVE = SINTRAN's ESWPFATAL slot; 2047B = SWPFATAL, i.e. the
        /// SWAPPER ITSELF reporting a fatal error.</summary>
        public ushort LastAnswerSwpfu { get; private set; }

        /// <summary>DIAGNOSTIC: the SWPSTAT value present in the message when we answered the most
        /// recent MON stop. NON-ZERO is what SINTRAN reads as "error answer from swapper" on the
        /// SWPFU=1 (LNEWSWAP) path, and nothing in this emulator ever writes this word - so if it
        /// is non-zero here, SINTRAN is reporting a swapper error we never intended.</summary>
        public ushort LastAnswerSwpStat { get; private set; }

        /// <summary>DIAGNOSTIC: how many TRAP stop records this servicer has posted to SINTRAN.
        /// 0 while the console shows a trap report means the trap did NOT come from us.</summary>
        public int TrapStopsPosted { get; private set; }

        /// <summary>DIAGNOSTIC: how many trap stops this servicer TRIED to post.</summary>
        /// <remarks>
        /// <para><b>The denominator that makes the count above checkable</b></para>
        /// <see cref="TrapStopsPosted"/> is incremented only on the SUCCESS path. A post that is
        /// DECLINED - no message could be resolved for the running process - returns false
        /// without touching it, and the decline is invisible from outside. So a lone
        /// trapsPosted=0 cannot tell "the CPU never trapped" from "every trap we tried to report
        /// was dropped", and those two call for opposite investigations.
        /// <para>
        /// Measured 2026-08-28: the octobus short bring-up reported trapsPosted=0 and that was
        /// read as "the ND-500 never raised a page fault", which would have sent the next session
        /// hunting in the CPU. With this pair, ATTEMPTED &gt; POSTED says the traps happened and
        /// were dropped here - the same shape as MonitorCallRestartsSeen against Taken, which
        /// exists for exactly this reason.
        /// </para>
        /// </remarks>
        public int TrapStopsAttempted { get; private set; }

        /// <summary>Highest micro-function code the histogram tracks. MICFU is a small code
        /// (23B/25B/26B and friends), so 64 covers the whole vocabulary with room to spare.</summary>
        private const int MicfuHistogramSize = 64;

        private readonly int[] _micfuCounts = new int[MicfuHistogramSize];

        /// <summary>DIAGNOSTIC: total mailbox messages this servicer has processed.</summary>
        public int MessagesProcessed { get; private set; }

        /// <summary>SWPFU is a small GOSW index (0..6 plus SWFMAX guard), so 16 is ample.</summary>
        private const int SwpfuHistogramSize = 16;

        private readonly int[] _swpfuCounts = new int[SwpfuHistogramSize];

        /// <summary>
        /// DIAGNOSTIC: SWPFU values seen when answering, named per SWPDECODER's GOSW list.
        /// Tells which SINTRAN swapper paths were actually exercised across the run.
        /// </summary>
        /// <remarks>
        /// <para><b>Arm 0 is NOT simply ESWPFATAL - it is also SWACTIVE, and that is the common case</b></para>
        /// SWPFU has TWO writers, and they use the same field for opposite directions:
        ///  - the ND-500 SWAPPER writes its request code (1 LNEWSWAP, 2 LSWPAGE, ...) when it calls out.
        ///  - the ND-100 writes SWACTIVE into SWMSG.SWPFU when it HANDS WORK OVER - MP-P2-N500.NPL:145011
        ///    inside 5ACTSWAPPER, and again at 133666. SWACTIVE is 0.
        /// So a bucket-0 count is dominated by handovers that the swapper has not answered yet, and
        /// reading it as "eighty fatal swapper errors" is wrong. Measured 2026-08-29 on the classic
        /// lane: ESWPFATAL:80 LNEWSWAP:112 LSWPAGE:84, on a run that completed the load normally -
        /// eighty real fatals would have stopped it. Hence the compound label.
        /// <para><b>Zero-as-both-sentinel-and-failure</b></para>
        /// This is the same shape as every other instrument trap in this tree: a value that means
        /// "nothing decided yet" sharing a slot with a value that means "it failed". The counter
        /// cannot separate them, so the NAME must not pretend it can.
        /// </remarks>
        public string SwpfuHistogram()
        {
            // Arm 0 carries BOTH meanings - see the remarks above. SWACTIVE first, because it
            // is what the ND-100 writes on every handover and therefore what most of the count is.
            string[] names = { "SWACTIVE-or-ESWPFATAL", "LNEWSWAP", "LSWPAGE", "LPRSUSPEND",
                               "LALLOPAGE", "LDATREADY", "LCLTSB" };
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < SwpfuHistogramSize; i++)
            {
                if (_swpfuCounts[i] == 0) continue;
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(i < names.Length ? names[i] : i.ToString())
                  .Append(':').Append(_swpfuCounts[i]);
            }
            return sb.Length == 0 ? "(none)" : sb.ToString();
        }

        /// <summary>DIAGNOSTIC: 24B (3MONCO) restart-after-monitor-call messages received.</summary>
        /// <summary>DIAGNOSTIC: how many monitor-call STOPS this servicer posted to SINTRAN.</summary>
        /// <remarks>
        /// <para><b>The missing third number</b></para>
        /// <see cref="MonitorCallRestartsSeen"/> against <see cref="MonitorCallRestartsTaken"/>
        /// answers "did the CPU take the restarts it was offered". It cannot answer "was a restart
        /// offered at all", because it starts counting at the offer - so a run where SINTRAN never
        /// comes back reports seen=taken and prints NO GAP, which reads as healthy.
        /// <para>
        /// Measured on the octobus short bring-up, 2026-08-29: two MON 377B stops posted
        /// (swpfu[LNEWSWAP:2]) against seen=1 taken=1. One stop never got a restart offer at all,
        /// and the pair called that "no gap". With this the chain reads POSTED -&gt; OFFERED -&gt;
        /// TAKEN, and the two failures separate: posted &gt; offered means SINTRAN never came back,
        /// offered &gt; taken means the CPU refused.
        /// </para>
        /// </remarks>
        public int MonitorCallStopsPosted { get; private set; }

        /// <summary>
        /// DIAGNOSTIC: of <see cref="MonitorCallStopsPosted"/>, how many were record-only stops whose
        /// answer (N5STA := 3, ring, doorbell, context save) the microword CPU wrote itself
        /// (<see cref="WriteMonitorCallStopRecord"/>). On the microword round this should equal
        /// MonitorCallStopsPosted; a shortfall means a stop went through the C# park path.
        /// </summary>
        public int MonitorCallStopsLeftToMicrocode { get; private set; }

        public int MonitorCallRestartsSeen { get; private set; }

        /// <summary>
        /// When set, the mailbox walk does NOT claim the process-activation MICFUs 23B 3START, 24B
        /// 3MONCO, 25B 3TRACO and 26B 3WMONCO: they are left at N5STA = 1 for the microword CPU's
        /// own IDLE poll, which claims them and runs MSG_START / MSG_CONMC / MSG_CONWR natively.
        /// Set by <c>Nd5000CpuProcessBridge</c> together with <c>CpuND5000UC.NativeMonitorCallExit</c>:
        /// with no C# park there is nothing for a C# restart to un-park, and serving a 3MONCO here
        /// would either race the microcode's claim or fall back to the canned answer that SINTRAN
        /// cannot tell from a real restart (ND5000UC rung 10, run672).
        /// </summary>
        public bool MicrocodeOwnsProcessActivations;

        /// <summary>DIAGNOSTIC: activation messages the walk saw and left to the microcode.</summary>
        public int ActivationsLeftToMicrocode { get; private set; }

        private static bool IsProcessActivationMicfu(ushort micfu)
            => micfu == (ushort)N5MicroFunction.StartProcess
            || micfu == (ushort)N5MicroFunction.MonitorCallContinue
            || micfu == (ushort)N5MicroFunction.TrapContinue
            || micfu == (ushort)N5MicroFunction.WaitMonitorCall;

        /// <summary>DIAGNOSTIC: X5SEM acquired before the answer write and ring insert.</summary>
        public int AnswerSemaphoreTaken { get; private set; }

        /// <summary>
        /// DIAGNOSTIC: the 10000-attempt X5SEM spin EXPIRED and we wrote the answer and
        /// mutated the ring anyway, unlocked. Any nonzero value means at least one answer
        /// raced the ND-100 ring producer.
        /// </summary>
        public int AnswerSemaphoreNotTaken { get; private set; }

        /// <summary>DIAGNOSTIC: answers whose pointer actually reached the X5FIF ring.</summary>
        public int AnswerRingInserted { get; private set; }

        /// <summary>DIAGNOSTIC: insert skipped - the ring header was not set up.</summary>
        public int AnswerRingSkippedNotInit { get; private set; }

        /// <summary>DIAGNOSTIC: insert skipped - the ring was full.</summary>
        public int AnswerRingSkippedFull { get; private set; }

        /// <summary>DIAGNOSTIC: answered with no mailbox header at all (X5 header base 0).</summary>
        public int AnswerNoMailboxHeader { get; private set; }

        /// <summary>
        /// DIAGNOSTIC: the ANSWER-DELIVERY chain - the middle link between "we posted a stop"
        /// and "SINTRAN came back". POSTED -&gt; OFFERED -&gt; TAKEN says what the two ENDS did;
        /// this says whether the middle actually carried the message.
        ///
        /// WHY IT EXISTS (2026-08-30). Four outcomes are possible here, three of them drop the
        /// ring insert, and two of those logged only under DEBUG_DETAIL while the fourth - a
        /// failed semaphore spin followed by an UNLOCKED ring write - logged nothing at all.
        /// So an ordinary run could answer a monitor call, never tell XN500 which message it
        /// was, and print nothing. At the console that is indistinguishable from "the other
        /// side never came back" - which is exactly the wrong conclusion to reach, because the
        /// defect would be ours.
        ///
        /// WHAT ITS SILENCE LICENSES: inserted == answers says only that every answer reached
        /// the ring. It says NOTHING about whether XN500 drained it, nor whether the interrupt
        /// that follows (host.AnswerWritten) was delivered or acted on.
        /// </summary>
        public string MonitorAnswerPathReport()
        {
            int handled = AnswerRingInserted + AnswerRingSkippedNotInit
                        + AnswerRingSkippedFull + AnswerNoMailboxHeader;
            var sb = new System.Text.StringBuilder();
            sb.Append($"answers={handled} inserted={AnswerRingInserted}");
            sb.Append($" skipped[notInit={AnswerRingSkippedNotInit} full={AnswerRingSkippedFull}");
            sb.Append($" noHeader={AnswerNoMailboxHeader}]");
            sb.Append($" sem[taken={AnswerSemaphoreTaken} NOT_TAKEN={AnswerSemaphoreNotTaken}]");
            if (AnswerSemaphoreNotTaken > 0)
                sb.Append("  <- UNLOCKED ring writes happened: an answer raced the ND-100 producer");
            if (AnswerRingSkippedNotInit > 0)
                sb.Append("  <- answers that NEVER reached the ring (header not set up)");
            if (AnswerRingSkippedFull > 0)
                sb.Append("  <- ring full: XN500 drained slower than we answered");
            if (handled == 0)
                sb.Append("  (no answer written at all this run - the failure is UPSTREAM of this instrument)");
            return sb.ToString();
        }

        /// <summary>DIAGNOSTIC: of those, how many the process host actually TOOK. A gap between
        /// seen and taken is a swapper that SINTRAN keeps restarting and that never runs, because
        /// a declined restart is still answered as though it had succeeded.</summary>
        public int MonitorCallRestartsTaken { get; private set; }

        /// <summary>
        /// Activation messages answered OK after an ATTACHED process host DECLINED them.
        /// </summary>
        /// <remarks>
        /// <para>Plan item 9.4. The three activation MICFUs (23B/25B start, 24B monitor-call
        /// continue, 26B wait-monitor-call) all set <c>understood = true</c> when the host declines,
        /// and the file says the effect plainly: "from SINTRAN's side 'resumed' and 'quietly not
        /// resumed' look identical - it just sends another one."</para>
        /// <para><b>Why this is not simply <see cref="MonitorCallRestartsSeen"/> minus
        /// <see cref="MonitorCallRestartsTaken"/>.</b> That difference is EXPECTED whenever no
        /// process host is attached at all - the pre-CPU flows - so failing on it would break every
        /// no-host path. The defect is narrower: a host that IS attached, looked at the message, and
        /// said no, after which SINTRAN is told yes. This counts only that.</para>
        /// <para>Non-zero is the signal the item asked for. It is counted rather than made fatal
        /// because declining is legitimate for a host that simply cannot take a process right now;
        /// what is NOT legitimate is reporting success for it, and fixing that means deciding what
        /// the microcode answers instead - which is boot-path behaviour on the env-gated lane.</para>
        /// </remarks>
        public int ActivationsDeclinedByAttachedHost => _activationsDeclinedByAttachedHost;

        private int _activationsDeclinedByAttachedHost;

        /// <summary>
        /// DIAGNOSTIC: one line per MON call ANSWERED here - the call number, its argument count and
        /// the message the answer was marshalled into.
        /// </summary>
        /// <remarks>
        /// Standoff 228: the argument-value block (<c>msgBase + 0x80 + 4k</c>) for k=2 lands exactly on
        /// the swapper's <c>SWPINFO</c> (<c>swMsg + 0x88</c>), so answering a 3-or-more-argument MON
        /// call into <c>swMsg</c> zeroes it and parks the swapper at LNEWSWAP's first gate. Knowing
        /// WHICH call and HOW MANY arguments is what separates the two candidate defects: a wrong
        /// slot layout, or an answer that should have been forwarded and went to the wrong message.
        /// Read it beside <see cref="MonitorCallRestartsSeen"/> / <see cref="MonitorCallRestartsTaken"/>.
        /// </remarks>
        public readonly System.Collections.Generic.List<string> MonAnswerLog
            = new System.Collections.Generic.List<string>();

        /// <summary>
        /// DIAGNOSTIC: the per-micro-function tally as "23B:1 26B:4 ...", octal codes, only the
        /// codes actually seen. Answers "did SINTRAN ever send us that restart" directly, which
        /// no single last-message field can.
        /// </summary>
        public string MicfuHistogram()
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < MicfuHistogramSize; i++)
            {
                if (_micfuCounts[i] == 0) continue;
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(System.Convert.ToString(i, 8)).Append("B:").Append(_micfuCounts[i]);
            }
            return sb.Length == 0 ? "(none)" : sb.ToString();
        }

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

        /// <summary>
        /// Every monitor call number posted as a stop, with how many times it was posted.
        /// </summary>
        /// <remarks>
        /// Uncapped, unlike <see cref="MonAnswerLog"/>, because the question it answers is
        /// "did call X ever happen in this run" and a 200-entry cap cannot answer that.
        /// <para>
        /// The call that matters most is <c>MON 0B</c> (ExitFromProgram): a DOM program that
        /// reaches it finished, and one that does not, did not. That distinction was made for
        /// weeks by looking for a marker string on the console instead, which is how eight
        /// programs came to be reported as running when none of them completed.
        /// </para>
        /// </remarks>
        public readonly System.Collections.Generic.Dictionary<ushort, int> MonCallsByNumber
            = new System.Collections.Generic.Dictionary<ushort, int>();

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
        /// Renders the page-fault census, with the reconciliation that makes it checkable.
        /// </summary>
        /// <returns>
        /// A multi-line report, or a line saying no page-fault records were posted.
        /// </returns>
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

        public string PageFaultCensusReport()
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
                sb.Append(" - none posted, on generation ").Append(Generation)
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

        /// <summary>DIAGNOSTIC: TRAPN of the most recent trap stop we posted (46B = page fault).</summary>
        public ushort LastTrapNumber { get; private set; }

        /// <summary>
        /// DMEMRD/DMEMWR messages answered 5ERANSWER with a 46B page-fault record, so SINTRAN's
        /// swapper brings the page in and the message is sent again (MP-P2-N500.NPL
        /// 135240-135367; nd500x fb39715 dmem_page_faults).
        /// </summary>
        public int DmemPageFaults { get; private set; }

        /// <summary>DIAGNOSTIC: trapping P of the most recent trap stop we posted.</summary>
        public uint LastTrapPc { get; private set; }

        /// <summary>DIAGNOSTIC: fault address of the most recent trap stop we posted.</summary>
        public uint LastTrapAddress { get; private set; }

        /// <summary>DIAGNOSTIC: the swapper's P register at its MON call - WHERE in the swapper
        /// the fatal decision was taken.</summary>
        public uint LastAnswerSavedP { get; private set; }

        /// <summary>DIAGNOSTIC: argument count of the most recent monitor-call stop.</summary>
        public uint LastAnswerArgCount { get; private set; }

        /// <summary>DIAGNOSTIC: first two argument VALUES of the most recent monitor-call stop.</summary>
        public uint LastAnswerArg0 { get; private set; }

        /// <inheritdoc cref="LastAnswerArg0"/>
        public uint LastAnswerArg1 { get; private set; }

        /// <summary>DIAGNOSTIC: how many 23B/25B start messages this servicer has ENTERED the
        /// handler for. 0 means SINTRAN's 3START never reached the mailbox walk at all.</summary>
        public int StartMessagesSeen { get; private set; }

        /// <summary>DIAGNOSTIC: MICFU of the most recent start message (23B StartProcess or
        /// 25B TrapContinue).</summary>
        public ushort LastStartMicfu { get; private set; }

        /// <summary>DIAGNOSTIC: SWMSG.SWPINFO (word 0o104/0o105) at the most recent start. This is
        /// the work pointer SWMESS:435 attaches; 0 = the swapper was started with NO work.</summary>
        public uint LastStartSwpInfo { get; private set; }

        /// <summary>DIAGNOSTIC: byte address of the most recent start message (SWMSG).</summary>
        public uint LastStartMsgBase { get; private set; }

        /// <summary>DIAGNOSTIC: X5CPU read out of the most recent 23B/25B start message.</summary>
        public ushort LastStartX5Cpu { get; private set; }

        /// <summary>The process number an activation message names (message halfword X5CPU).</summary>
        public ushort ReadMessageX5Cpu(uint msgByteAddress)
            => host.ReadNd100Word(msgByteAddress + (uint)(N5MessageOffsets.X5CPU * 2));

        /// <summary>
        /// DIAGNOSTIC: SWMSG.SWPFU - the swapper function code SINTRAN's SWPDECODER decodes.
        /// <para>
        /// WHY THIS EXISTS. A run showed the swapper's MON 377B answered K=1 / FUNCV=0o1013
        /// ("Illegal monitor call number") 48 times out of 88, while two CONSECUTIVE calls with
        /// byte-identical by-reference arguments got opposite answers - so the field SINTRAN
        /// actually rejects on is NOT among the arguments we were logging. SWPDECODER is a GOSW
        /// on SWPFU, so this is that field. Log it beside every 377B and the discriminator stops
        /// being invisible.
        /// </para>
        /// </summary>
        public ushort ReadMessageSwpfu(uint msgByteAddress)
            => host.ReadNd100Word(msgByteAddress + (uint)(N5MessageOffsets.SWPFU * 2));

        /// <summary>DIAGNOSTIC: SWMSG.SWPST - swapper status, read beside SWPFU.</summary>
        public ushort ReadMessageSwpst(uint msgByteAddress)
            => host.ReadNd100Word(msgByteAddress + (uint)(N5MessageOffsets.SWPST * 2));

        /// <summary>Reads TRAPN (offset 0o16) from a message block.</summary>
        /// <remarks>
        /// WHY: SINTRAN's 5ACTSWAPPER computes the swapper's work reason as the HIGH BYTE of
        /// TRAPN (MP-P2-N500.NPL:2875-2883) - `SWPST := TRAPN SHZ -10`. Callers pack their MSW
        /// code in first: TRAPDECODER does `MSWPFAULT SHZ 10 + D` at 135361. Then 145047 writes
        /// TRAPN BACK AS THE LOW BYTE ONLY, so serving a message ERASES its reason - a second
        /// activation of the same message reads a zero high byte and yields fn 0 = MSWFI.
        /// Measured 2026-08-25: the run reaches SWPST=0x000A (MSWPFAULT, correctly packed and
        /// dispatched as idx 10) and later SWPST=0x0000, which sends the swapper into idx 0
        /// (free/finish) where it range-checks an id nobody set and stops with 0o2067.
        /// This reader exists to watch TRAPN go 0x0A26 -> 0x0026 at the moment it happens,
        /// because a gate-boundary dump samples the stripped value either way and cannot tell
        /// "never packed" from "packed then stripped".
        /// </remarks>
        public ushort ReadMessageTrapn(uint msgByteAddress)
            => host.ReadNd100Word(msgByteAddress + (uint)(N5MessageOffsets.TRAPN * 2));

        /// <summary>Reads N5STA RAW - power-fail high bits NOT masked off.</summary>
        /// <remarks>
        /// RAW IS THE WHOLE POINT. Two SINTRAN guards disagree about the high bits and a
        /// masked dump hides exactly the difference:
        ///   MP-P2-N500.NPL:136015  `IF A/p000 &lt;&gt; 0 GO EMPTY` - the swap-wait FIFO drain
        ///     REFUSES to serve an entry with any power-fail bit set, and does so WITHOUT
        ///     advancing the fetch pointer, so that entry blocks the queue head indefinitely.
        ///   MP-P2-N500.NPL:135575  `IF A/77 = SWPPING` - LNEWSWAP masks the same bits off,
        ///     i.e. real SINTRAN EXPECTS them to be present and ignores them.
        /// So a message carrying stray high bits looks perfectly healthy to every masked read
        /// while silently failing the drain. We preserve the 160000B bits on answer by design;
        /// this reader is here to prove we never SET one that SINTRAN did not.
        /// </remarks>
        /// <summary>
        /// Reads MICFU (offset 0o6) from a message block.
        /// </summary>
        /// <remarks>
        /// WHY THIS EXISTS. SINTRAN's swapper-activation path branches on this field FIRST:
        /// MP-P2-N500.NPL:145040 "IF 3SWMESS=D THEN", where D is the message MICFU - the load and
        /// the test sit adjacent at the sibling site 135601-135604 ("*MICFU@3 LDATX ; A=:D ;
        /// IF 3SWMESS=D"). 3SWMESS is MICFU 5.
        ///
        /// The two arms are NOT symmetric, and that asymmetry is the whole point:
        ///   MICFU == 5  -&gt; "message to swapper": the function comes from SWFUN. SWFUN has THREE
        ///                  references in the entire NPL (133640, 135607, 145043) and ALL THREE are
        ///                  LDATX loads - there is no store to it anywhere. SINTRAN never clears it;
        ///                  the ND-500 side owns it and is expected to write a fresh one per message.
        ///                  So this arm has NO self-clear.
        ///   otherwise   -&gt; trap arm (145045-145054): loads TRAPN, takes SWPST from its HIGH byte,
        ///                  then stores TRAPN back masked to its LOW byte. That masked store IS the
        ///                  close - serving a message erases its own reason, so a second activation
        ///                  reads a zero high byte and yields fn 0 instead of repeating.
        ///
        /// MEASURED on the LED-FORTRAN-A01 stall: TRAPN is only ever 0x0000 or 0x0026 across 133k
        /// samples and NEVER 0x0A26, so the strip is real and is not being undone. Yet SWPST reads
        /// 0x000A, which the trap arm cannot produce from a zero high byte. That contradiction points
        /// at the 3SWMESS arm being taken; this reader confirms or refutes it directly.
        ///
        /// ANSWER-IN-PLACE MAKES THIS OUR FIELD TO GET WRONG. The microcode answers a process's own
        /// activation message with N5STA:=3 and MICFU UNTOUCHED (which is why DECOMESS accepts any of
        /// 3MONCO/3TRACO/3START/3WMONCO and dispatches on STOPR instead). MICFU therefore INHERITS
        /// from whatever last activated that message - a process last activated as a swapper message
        /// still reads 5 when a later trap or monitor-call stop is posted into it. Note SINTRAN also
        /// writes MICFU on its own paths (133661 "3START; *MICFU@3 STATX", 135636 "3TRACO; ..."), so
        /// overwriting it after SINTRAN sets it is the same bug from the other end.
        /// </remarks>
        /// <summary>
        /// Reads HSWPI / SWPINFO (offset 0o104) from a message block - the swapper-info pointer.
        /// </summary>
        /// <remarks>
        /// A CLEAN DISCRIMINATOR FOR LNEWSWAP'S ERROR ARM. HSWPI is zeroed in exactly ONE place in
        /// the whole NPL - MP-P2-N500.NPL:135551, inside LNEWSWAP's "Error-answer from swapper?"
        /// branch ("*AAX HSWPI-SWPST; STZTX", followed at 135553 by SWPIN := 0). Its only other uses
        /// are a write at 133654 on the MSWSTART path and the read at LNEWSWAP's own entry
        /// (135470 "*AAX HSWPI; LDDTX", 135474 "IF D&gt;&lt;0 THEN" = "any proc currently served?").
        ///
        /// So it reads directly:
        ///   HSWPI == 0  -&gt; the error branch has run at least once, and LNEWSWAP is now entering its
        ///                  "no proc currently served" arm (self-reinforcing once it fires).
        ///   HSWPI != 0  -&gt; the error branch has NEVER run, and whatever is spinning is elsewhere.
        ///
        /// Measured to settle whether LNEWSWAP's error arm is the LED-FORTRAN-A01 MON 50B spin. It is
        /// worth having because SWPST is BIDIRECTIONAL - written at 145054 as the reason going TO the
        /// swapper, read at 135544 as the swapper's status coming BACK where non-zero means error -
        /// so a non-zero SWPST does NOT by itself prove the error arm ran. HSWPI does.
        /// </remarks>
        /// <summary>
        /// Reads the LOW halfword of the HSWPI double (offset 0o104 + 1).
        /// </summary>
        /// <remarks>
        /// Read the RAW halfword rather than going through a symbol: SWPIN (0o105) is the next entry
        /// in the symbol table and occupies the same slot as HSWPI's low half, so trusting the name
        /// here would name the wrong thing. See ReadMessageSwpinfo for why HSWPI is a double.
        /// </remarks>
        /// <summary>
        /// ONE-SHOT: locate SINTRAN's X500DF global mailbox header by SCANNING the MPM window and
        /// validating each candidate, rather than deriving its address from a recipe.
        /// </summary>
        /// <remarks>
        /// WHY A SCAN. On the ND500 generation IServicerHost.MailboxHeaderBase returns 0
        /// (NDBusND500IF.cs) - our host does not expose the header because the ND500 servicer has
        /// no need of it. SINTRAN maintains it regardless: MP-P2-N500.NPL:131607 uses X500DF
        /// unconditionally. So the structure IS in the MPM and we simply do not know where.
        /// Two address recipes were proposed and one was withdrawn as wrong, so this does not guess:
        /// it tests every 2-byte-aligned candidate against constraints that a real header satisfies
        /// and random memory almost never does.
        ///
        /// LAYOUT (byte offsets from the header base; word offsets doubled):
        ///   X5MXF +0x0A  capacity   - 131637 "MX5PROCS; *AAX X5MXF-X5FIF; STATX" so it IS the
        ///                             capacity, not a pointer [V]
        ///   X5SWH +0x50  take  (Hente)
        ///   X5SWF +0x52  fill  (Fylle)   - consecutive with take, which is why 135761 loads both
        ///                                  as ONE double
        ///   X5SWB +0x54  fifo buffer address, stored as a CNVWADR DOUBLE (high halfword then low,
        ///                value is a WORD address, so x2 for bytes) - same encoding as HSWPI
        ///
        /// THE SELF-CHECK that makes a candidate falsifiable in one read: X5SWB must decode to an
        /// address INSIDE the MPM window. A wrong base decodes to garbage and is rejected.
        ///
        /// CAUTION - there are TWO fifos in this header and they must not be confused:
        ///   swap-wait fifo        X5SWH@0o50 X5SWF@0o51 X5SWB@0o52   &lt;- THIS one (the swapper stall)
        ///   message-comm fifo     X5HEN@0o3  X5FYL@0o4  X5FIF@0o6-7
        /// Both draw their capacity from the same X5MXF cell, so capacity alone cannot tell them
        /// apart. Note also X5MXF@5 lives in this GLOBAL header while X5ACT@5 lives in the PER-CPU
        /// extension block - same offset, different structures, no aliasing.
        /// </remarks>
        /// <summary>
        /// Byte address of the swap-fifo header once ScanForSwapFifoHeader has confirmed it,
        /// else 0. NOT a constant: it is discovered per run and must never be hardcoded - the
        /// scan validates it, a literal would silently rot if SINTRAN lays out differently.
        /// </summary>
        /// <summary>
        /// N5STA of each process message SNAPSHOTTED AT DOORBELL (level-12) TIME, plus a ring of
        /// the recent values. 0xFFFF = never sampled.
        /// </summary>
        /// <remarks>
        /// WHY A SEPARATE SAMPLING POINT. SINTRAN routes the whole swapper decode on N5STA read at
        /// ONE moment - MP-P2-N500.NPL:135012, inside CHN5STATUS, entered from the doorbell:
        ///
        ///   135013  IF A=ANSWER THEN ... CALL DECOMESS   -&gt; MCHANDEL -&gt; 137241 -&gt; SWPDECODER
        ///   135052  ELSE IF A=MSGN500 OR A=WAITING THEN
        ///   135061     CALL XTER500; GO LREG             &lt;- message DROPPED, silently
        ///
        /// DECOMESS - and therefore the entire swapper decode - is reachable ONLY when N5STA reads
        /// ANSWER(3) AT THAT INSTANT. Every cell this emulator prints on the MON 377B trail is
        /// DOWNSTREAM of that decision, which is why they can all read correct while the cycle
        /// never turns: they are measured after a branch that may never have been taken.
        ///
        /// A MON-377B-boundary sample cannot answer it. WAITING at MON 377B time is the EXPECTED
        /// value for a running process and says nothing about what CHN5STATUS saw. Hence a distinct
        /// snapshot taken where the doorbell is rung.
        /// </remarks>
        public ushort DoorbellN5Sta0 { get; private set; } = 0xFFFF;

        /// <summary>N5STA of process 1's message at the last doorbell. 0xFFFF = never sampled.</summary>
        public ushort DoorbellN5Sta1 { get; private set; } = 0xFFFF;

        /// <summary>Doorbell rings seen, so a stalled doorbell is distinguishable from a stale value.</summary>
        public uint DoorbellCount { get; private set; }

        /// <summary>
        /// Snapshot both process messages' N5STA at doorbell time. Call from the level-12 latch.
        /// </summary>
        public void NoteDoorbellN5Sta()
        {
            DoorbellCount++;
            uint m0 = GetProcessMessageAddress(0);
            uint m1 = GetProcessMessageAddress(1);
            // Never let a diagnostic fault the doorbell path - it is on the interrupt line.
            try { if (m0 != 0) { DoorbellN5Sta0 = host.ReadNd100Word(m0 + (uint)(N5MessageOffsets.N5STA * 2)); } }
            catch (System.Exception) { }
            try { if (m1 != 0) { DoorbellN5Sta1 = host.ReadNd100Word(m1 + (uint)(N5MessageOffsets.N5STA * 2)); } }
            catch (System.Exception) { }
        }

        /// <summary>Last stop-record write traced: what we wanted, what was there, what resulted.</summary>
        public string StopRecordTrace { get; private set; } = "";

        public uint SwapFifoHeaderBase { get; private set; }

        /// <summary>
        /// take/fill/depth of the SWAP-WAIT fifo (X5SWH/X5SWF at +0x50/+0x52), for sampling
        /// THROUGH a stall rather than once.
        /// </summary>
        /// <remarks>
        /// The header address must come from the scan first. Sampling matters more than it
        /// looks: a one-shot read fires at the first call - i.e. during BOOT - and says nothing
        /// about the state during a later stall. That is the stage-boundary trap, and it caught
        /// this probe on its first outing (it reported depth=1 from early boot while the
        /// question was about the stall thousands of records later).
        ///
        /// Reads the SWAP-WAIT pair (0o50/0o51), NOT the message-communication fifo (0o3/0o4).
        /// Both share the X5MXF capacity cell, so capacity cannot tell them apart.
        /// </remarks>
        public string ReadSwapFifoState()
        {
            uint b = SwapFifoHeaderBase;
            if (b == 0) { return ""; }
            ushort mxf = host.ReadNd100Word(b + 0x0Au);
            ushort take = host.ReadNd100Word(b + 0x50u);
            ushort fill = host.ReadNd100Word(b + 0x52u);
            int depth = mxf == 0 ? -1 : (fill >= take ? fill - take : mxf - take + fill);
            return " | FIFO take=" + take + " fill=" + fill + " depth=" + depth + " cap=" + mxf;
        }

        public string ScanForSwapFifoHeader(uint windowBytes = 0x20000u)
        {
            uint mpmBase = host.Nd500AddressBase;
            if (mpmBase == 0) { return " | FIFO-SCAN: no MPM base"; }

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append(" | FIFO-SCAN base=0x").Append(mpmBase.ToString("X8")).Append(':');

            int hits = 0;
            for (uint off = 0; off + 0x58u < windowBytes && hits < 6; off += 2u)
            {
                uint b = mpmBase + off;

                // Capacity must be small and positive (MX5PROCS-ish). Rejects the vast majority.
                ushort mxf = host.ReadNd100Word(b + 0x0Au);
                if (mxf == 0 || mxf > 64) { continue; }

                // Take and fill must both be valid indices into a fifo of that capacity.
                ushort take = host.ReadNd100Word(b + 0x50u);
                ushort fill = host.ReadNd100Word(b + 0x52u);
                if (take >= mxf || fill >= mxf) { continue; }

                // THE SELF-CHECK: X5SWB is a CNVWADR double naming a WORD address; doubled it must
                // land inside the MPM window or this candidate is not a header at all.
                uint swb = (((uint)host.ReadNd100Word(b + 0x54u)) << 16) | host.ReadNd100Word(b + 0x56u);
                uint swbByte = swb * 2u;
                if (swbByte < mpmBase || swbByte >= mpmBase + windowBytes) { continue; }

                hits++;
                if (SwapFifoHeaderBase == 0) { SwapFifoHeaderBase = b; }
                sb.Append(" [+0x").Append(off.ToString("X5"))
                  .Append(" MXF=").Append(mxf)
                  .Append(" take=").Append(take)
                  .Append(" fill=").Append(fill)
                  .Append(" depth=").Append((fill >= take ? fill - take : mxf - take + fill))
                  .Append(" SWB=0x").Append(swbByte.ToString("X8")).Append(']');
            }
            if (hits == 0) { sb.Append(" NO CANDIDATE"); }
            return sb.ToString();
        }

        /// <summary>
        /// Reads SPFLA (message word offset 0o143) - SINTRAN's CONTINUATION VECTOR.
        /// </summary>
        /// <remarks>
        /// WHY THIS MATTERS MORE THAN STOPR. The FIRST thing DECOMESS does is vector on this cell,
        /// BEFORE it ever looks at STOPR:
        ///
        ///   135161  T:=5MBBANK; *AAX SPFLA; LDATX; AAX -SPFLA
        ///   135165  IF A&gt;&lt;0 THEN A=:P FI      % GOTO ROUTINE ADDR FOUND IN SPFLAG
        ///   ...
        ///   135204  *AAX STOPR; LDATX          % the dispatch, only reached if SPFLA was 0
        ///   135210  IF A=MOCALL THEN CALL MCHANDLE
        ///   135221  ELSE IF A=TRAPCODE THEN CALL TRAPDECODER
        ///
        /// "A=:P" writes A into the PROGRAM COUNTER. So a NON-ZERO SPFLA makes DECOMESS jump to a
        /// parked routine and the STOPR dispatch NEVER EXECUTES - which would route a monitor-call
        /// stop anywhere at all, regardless of STOPR being correctly set to MOCALL(1).
        ///
        /// Continuations are expected to clear it on entry (INCLCK 137216, INFWRIT 142340,
        /// INFRRE 143113, INSMONCO 147334, INLDATREADY 136431; LNEWSWAP's error arm also clears it
        /// at 135555-135561). A stale non-zero value therefore means some continuation did not.
        ///
        /// WHY NOT TRAPN: measured TRAPN=0x0A26 and SWPST=0x0A are PROOF TRAPDECODER RAN, not a
        /// cause - TRAPDECODER packs the 0x0A itself at 135361-135364 and 5ACTSWAPPER strips it at
        /// 145047. DECOMESS never reads TRAPN at all. Writing TRAPN on our MOCALL stop would change
        /// nothing about the dispatch; it would be patching a fingerprint.
        ///
        /// OFFSET NOTE: the symbol is word offset 0o143 = 99 decimal, so the BYTE offset is 198
        /// (0xC6). A byte figure of 0x86 was quoted alongside the same octal symbol and does not
        /// follow from it (0x86 would be word 0o103); the octal symbol is used here.
        /// </remarks>
        public ushort ReadMessageSpfla(uint msgByteAddress)
            => host.ReadNd100Word(msgByteAddress + 99u * 2u); // 99 = 0o143 (C# has no octal literal)

        /// <summary>Reads NUMPA (0o12) - the halfword IMMEDIATELY AFTER STOPR.</summary>
        /// <remarks>
        /// DIAGNOSTIC PAIRING. SINTRAN stores N100A with STDTX - a DOUBLE - so it occupies 0o11
        /// AND 0o12 together, clobbering STOPR and NUMPA as a pair. So when STOPR shows an
        /// address-looking high halfword, NUMPA decides how it got there:
        ///   NUMPA = a plausible address LOW half  -> a 32-bit address write landed on the pair
        ///   NUMPA = a small sane argument count    -> only STOPR was disturbed, single halfword
        /// Different bugs, different places to look, one read to separate them.
        /// </remarks>
        public ushort ReadMessageNumpa(uint msgByteAddress)
            => host.ReadNd100Word(msgByteAddress + (uint)(N5MessageOffsets.NUMPA * 2));

        /// <summary>Reads MCNO (0o13) - our MOCALL path writes the mon number here.</summary>
        public ushort ReadMessageMcno(uint msgByteAddress)
            => host.ReadNd100Word(msgByteAddress + (uint)(N5MessageOffsets.MCNO * 2));

        /// <summary>Reads STOPR (0o11) - the cell DECOMESS dispatches on when SPFLA is zero.</summary>
        public ushort ReadMessageStopr(uint msgByteAddress)
            => host.ReadNd100Word(msgByteAddress + (uint)(N5MessageOffsets.STOPR * 2));

        public ushort ReadMessageSwpinfoLow(uint msgByteAddress)
            => host.ReadNd100Word(msgByteAddress + (uint)(N5MessageOffsets.SWPINFO * 2) + 2u);

        public ushort ReadMessageSwpinfo(uint msgByteAddress)
            => host.ReadNd100Word(msgByteAddress + (uint)(N5MessageOffsets.SWPINFO * 2));

        public ushort ReadMessageMicfu(uint msgByteAddress)
            => host.ReadNd100Word(msgByteAddress + (uint)(N5MessageOffsets.MICFU * 2));

        public ushort ReadMessageN5StaRaw(uint msgByteAddress)
            => host.ReadNd100Word(msgByteAddress + (uint)(N5MessageOffsets.N5STA * 2));

        /// <summary>
        /// The activation message each process was started on, indexed by X5CPU.
        /// <para>
        /// WHY THIS EXISTS. <see cref="ActiveProcessMessageAddress"/> is a SINGLE pointer, and it
        /// is CLEARED the moment any message is answered ("cleared", in AnswerMessage). That models
        /// one message in flight, but the machine has ONE MESSAGE PER PROCESS - the microcode
        /// answers a process's OWN activation message in place (MESSBUFF), which is exactly why
        /// DECOMESS accepts 3MONCO/3TRACO/3START/3WMONCO and dispatches on STOPR.
        /// </para>
        /// <para>
        /// MEASURED 2026-08-24, CPU-STAT under real SINTRAN, two faults at one PC one byte apart:
        ///   addr=0x08001800 faultSeq=74 took=True    &lt;- posted, answered, pointer CLEARED
        ///   addr=0x08001801 faultSeq=75 took=False   &lt;- nothing left to post on
        /// and because PGF is classified Fatal, that refusal CRASHED the CPU
        /// ("FATAL TRAP: PGF ... The Swapper stopped") rather than re-parking. The process had a
        /// perfectly good message; the servicer had simply forgotten which one was its.
        /// </para>
        /// Small fixed array rather than a dictionary: X5CPU is a handful of processes and this is
        /// touched on every trap. Index 0 is valid (the swapper is process 0), so 0 means "none".
        /// </summary>
        private readonly uint[] _processMessageByX5Cpu = new uint[MaxProcesses];

        /// <summary>How many process slots <see cref="_processMessageByX5Cpu"/> covers.</summary>
        private const int MaxProcesses = 64;

        /// <summary>
        /// Which process is currently loaded on the CPU, or -1 when none is. Set by the bridge,
        /// which owns that knowledge (it performs the context switch). Used only to pick the right
        /// message when a trap arrives after <see cref="ActiveProcessMessageAddress"/> was cleared.
        /// </summary>
        public int TrapProcessX5Cpu { get; set; } = -1;

        /// <summary>Records the activation message a process was started on.</summary>
        /// <param name="x5cpu">Process number from the message.</param>
        /// <param name="msgByteAddress">The message it was started on.</param>
        private void RememberProcessMessage(ushort x5cpu, uint msgByteAddress)
        {
            if (x5cpu < MaxProcesses)
                _processMessageByX5Cpu[x5cpu] = msgByteAddress;
        }

        /// <summary>
        /// The activation message a process was started on, or 0 when it has never been started.
        /// </summary>
        /// <param name="x5cpu">Process number.</param>
        /// <returns>Message byte address, or 0.</returns>
        public uint GetProcessMessageAddress(ushort x5cpu)
            => x5cpu < MaxProcesses ? _processMessageByX5Cpu[x5cpu] : 0u;

        /// <summary>
        /// WHICH MESSAGE A STOP IS ANSWERED ON. The hardware rule, restated:
        /// <b>a stop is answered on the RUNNING process's own message.</b>
        /// <para>
        /// The microcode has one message per process (MESSBUFF) and answers the running process's
        /// OWN activation message in place - which is exactly why DECOMESS accepts
        /// 3MONCO/3TRACO/3START/3WMONCO and dispatches on STOPR. Its "current message" pointer
        /// (<c>srf[ADR_MESS]</c>) is part of the PROCESS CONTEXT and moves only when the context
        /// does. <see cref="ActiveProcessMessageAddress"/> - a single field claimed by whichever
        /// process was started or restarted LAST, and cleared on every answer - has no counterpart
        /// in hardware. It is the emulation's invention and it was the defect.
        /// </para>
        /// <para>
        /// MEASURED 2026-08-25 (CPU-STAT under real SINTRAN), and independently reproduced by the
        /// ND-500-CPU lane. All 124 of the swapper's MON 377B calls were made while process 0 was
        /// loaded, yet only 78 were answered on process 0's message:
        /// <code>
        ///   answered on 0x420D30 (process 0's own), loaded=0 : 78  -> ALL K=0 success
        ///   answered on 0x420E30 (process 1's),     loaded=0 : 46  -> ALL K=1 FUNCV=0x20B
        /// </code>
        /// MON 377B is N5SWAP, the swapper's PRIVATE call. Posted on process 1's message, SINTRAN
        /// sees a non-swapper process issuing it and answers 1013B "illegal monitor call number" -
        /// which is CORRECT. The pointer trail names the mechanism exactly: 46 x
        /// <c>ACTIVE-MSG 0 -> 0x420E30 (start-taken)</c>, i.e. a start of the DOMAIN claimed the
        /// global while the SWAPPER was the process actually stopping.
        /// </para>
        /// <para>
        /// PRECEDENCE IS THE WHOLE FIX. The pre-existing fallback tried
        /// <c>GetProcessMessageAddress</c> only when the global was ZERO - written for a different
        /// symptom (a CLEARED pointer after a double fault). Our defect is a WRONG pointer,
        /// non-zero throughout, so that branch never ran. Asking the process FIRST, and the global
        /// only when the process identity is genuinely unknown, fixes both at once.
        /// </para>
        /// <para>
        /// This special-cases nothing - not MON 377B, not the swapper, not the domain - and
        /// degrades safely: a process with no remembered message (e.g. the microword lane, which
        /// establishes its message via <see cref="SetActiveProcessMessageFromView"/> and does not
        /// record per-process, or a unit test that never started one) falls back to exactly the
        /// previous behaviour.
        /// </para>
        /// </summary>
        /// <param name="why">Call site, for the trail when the two sources disagree.</param>
        /// <returns>The message to answer on, or 0 when neither source knows one.</returns>
        /// <summary>
        /// Could a stop be answered right now - i.e. is there ANY message to answer it on?
        /// </summary>
        /// <remarks>
        /// ASKS THE SAME QUESTION <see cref="ResolveMessageForRunningProcess"/> ANSWERS, in the
        /// same preference order, without logging or side effects. It exists so a CALLER can
        /// decide whether to take a call without duplicating the selection rule and drifting
        /// away from it.
        ///
        /// WHY IT WAS NEEDED. Nd500CpuProcessBridge.OnMonitorCall used to guard on
        /// <see cref="ActiveProcessMessageAddress"/> alone and decline the call when it was 0.
        /// But that field is CLEARED BY EVERY ANSWER - a running process legitimately has it at
        /// zero - so the guard rejected calls the answer path immediately below it would have
        /// resolved perfectly well from the per-process map. The CPU then halted with
        /// "sink attached but call not taken".
        ///
        /// MEASURED on the ND-5000 lane 2026-08-27: six halts in one corpus run, on MON 2
        /// (OutByte), 26 (32B) and 75 (113B) - so PROGRAMS HALTED WHEN THEY TRIED TO PRINT.
        /// CODE-COVERAGE appearing to produce no output was this: released from an InByte park,
        /// resumed, and its first act - MON 2 to print its welcome - was declined.
        /// </remarks>
        public bool CanAnswerStopOnSomeMessage
            => (TrapProcessX5Cpu >= 0 && GetProcessMessageAddress((ushort)TrapProcessX5Cpu) != 0)
               || ActiveProcessMessageAddress != 0;

        private uint ResolveMessageForRunningProcess(string why)
        {
            uint owned = TrapProcessX5Cpu >= 0 ? GetProcessMessageAddress((ushort)TrapProcessX5Cpu) : 0u;
            if (owned == 0)
            {
                // Identity unknown (never started through the path that records it, e.g. the
                // microword lane) - previous behaviour. Say so: silently degrading to the global
                // is how a "fix" that never actually selected anything would look from outside.
                if (ActiveProcessMessageAddress != 0)
                {
                    NoteMessage($"  MSG-SELECT {why}: process {TrapProcessX5Cpu} has no recorded "
                        + $"message - falling back to ActiveProcessMessageAddress 0x{ActiveProcessMessageAddress:X8}");
                }
                return ActiveProcessMessageAddress;
            }

            // Record every divergence. This IS the bug being corrected, so it must stay visible:
            // if it ever stops appearing, either the defect is gone or the trail has been lost,
            // and those two must not look the same.
            if (owned != ActiveProcessMessageAddress && ActiveProcessMessageAddress != 0)
            {
                NoteMessage($"  MSG-SELECT {why}: process {TrapProcessX5Cpu} owns 0x{owned:X8}, "
                    + $"ActiveProcessMessageAddress was 0x{ActiveProcessMessageAddress:X8} - using the process's own");
            }
            return owned;
        }

        /// <summary>
        /// DIAGNOSTIC: every process that has a remembered activation message, plus which process
        /// the bridge says is currently loaded.
        /// <para>
        /// WHY THIS EXISTS (2026-08-25). The measured defect is that a stop is answered on
        /// <see cref="ActiveProcessMessageAddress"/> - a SINGLE pointer set by whichever process was
        /// started/restarted LAST - so the swapper's private MON 377B (N5SWAP) gets written into
        /// CPU-STAT's message and SINTRAN rightly answers 1013B "illegal monitor call number".
        /// Measured: 78 x 377B on the swapper's own message 0x420D30 ALL succeeded; 46 x 377B on
        /// CPU-STAT's 0x420E30 ALL failed, both from the SAME caller (ret=0x08008255).
        /// </para>
        /// <para>
        /// The intended fix is to answer on the RUNNING process's own message. That fix can only
        /// work if this map is actually populated - it is written ONLY at "start-taken"
        /// (<see cref="RememberProcessMessage"/>), so a process that reached the CPU by any other
        /// route has no entry and the fix would silently do nothing. Printing the map is what tells
        /// those two apart, instead of reading a null result as "the fix did not help".
        /// </para>
        /// </summary>
        public string ProcessMessageMapReport()
        {
            var sb = new System.Text.StringBuilder("PROCESS-MESSAGE MAP: ");
            int found = 0;
            for (int i = 0; i < MaxProcesses; i++)
            {
                if (_processMessageByX5Cpu[i] == 0) continue; // 0 = never started, index 0 IS valid
                if (found++ > 0) sb.Append(' ');
                sb.Append($"X5CPU={i}->0x{_processMessageByX5Cpu[i]:X8}");
            }
            if (found == 0) sb.Append("(EMPTY - nothing was ever recorded)");
            sb.Append($" | loaded process (TrapProcessX5Cpu) = {TrapProcessX5Cpu}");
            sb.Append($" | ActiveProcessMessageAddress = 0x{ActiveProcessMessageAddress:X8}");
            return sb.ToString();
        }

        /// <summary>
        /// ND-500 PHYSICAL byte address of a process's context block. The microcode addresses
        /// these as process-index &lt;&lt; 8 (011474B/011477B), one block per process 400B = 256
        /// bytes apart; this is the same geometry the start path already uses, hoisted so the
        /// context SWITCH can address a process other than the one being started.
        /// </summary>
        public uint GetProcessContextAddress(ushort x5cpu)
        {
            uint ctxAreaBase = ContextBlockAreaBase;
            if (ctxAreaBase == 0 && host.TryGetContextBlockAreaBase(out uint patchedBase))
            {
                ctxAreaBase = patchedBase;
            }
            if (ctxAreaBase != 0)
            {
                return ctxAreaBase + 0x100u + 0x100u * (uint)x5cpu;
            }
            // KNOWN-WRONG PLACEHOLDER - counted so its reachability is a number (plan item 5).
            // See ContextBlockPlaceholderUses.
            _contextBlockPlaceholderUses++;
            return 0x800u + 0x100u * ((uint)x5cpu + 1u);
        }

        /// <summary>
        /// How many times the KNOWN-WRONG <c>0x800</c> context-block base was used because the real
        /// one could not be obtained.
        /// </summary>
        /// <remarks>
        /// <para>The real base is patched by SINTRAN into control-store cell <c>007773B</c> at CS-load
        /// and read from there; on a live SINTRAN III L, MEMORY-CONFIGURATION reports the register
        /// block at ND-500 page 124B = <c>0x2A000</c>, not <c>0x800</c>. Falling back reads unrelated
        /// memory and hands the CPU a nonsense P - measured at <c>0x00210698</c>.</para>
        /// <para>It is kept only so no-station flows behave as before, which makes its reachability the
        /// whole question. Zero here across the real flows means the fallback can become a loud refusal
        /// instead of a wrong address; non-zero names the paths that would break. Counted rather than
        /// thrown for the same reason as <c>D,SETLIM</c> and <c>UNLOCK</c> - the decision needs the
        /// number first.</para>
        /// </remarks>
        public int ContextBlockPlaceholderUses => _contextBlockPlaceholderUses;

        private int _contextBlockPlaceholderUses;

        /// <summary>DIAGNOSTIC: ND-500 byte address of the context block the most recent start
        /// resolved to (ContextBlockAreaBase + 0x100 + 0x100*X5CPU). Compare against where
        /// SINTRAN actually staged P: a mismatch means we declined a perfectly good start.</summary>
        public uint LastStartContextAddress { get; private set; }

        /// <summary>DIAGNOSTIC: whether the process host TOOK the most recent start. False means
        /// the servicer answered the placeholder way, leaving SWPFU = SWACTIVE(0) - which SINTRAN
        /// decodes as ESWPFATAL ("Fatal error from Swapper").</summary>
        public bool LastStartTaken { get; private set; }

        /// <summary>Register index of the most recent 17B deposit (diagnostic).</summary>
        public int LastDepositRegister { get; private set; } = -1;

        /// <summary>Value of the most recent 17B deposit (diagnostic).</summary>
        public uint LastDepositValue { get; private set; }

        /// <summary>Whether the most recent 17B deposit actually reached a CPU.</summary>
        public bool LastDepositApplied { get; private set; }

        /// <summary>
        /// The MICFU code of the last mailbox message processed by the activate/answer
        /// engine, or null if no message has been processed. Diagnostic/test hook.
        /// </summary>
        public N5MicroFunction? LastProcessedMicroFunction { get; private set; }

        /// <summary>
        /// Byte address of the last mailbox message processed. Diagnostic/test hook.
        /// </summary>
        public uint LastProcessedMessageAddress { get; private set; }

        /// <summary>
        /// Raised when the activate/answer engine has processed a mailbox message —
        /// BEFORE the answer status is written (S0 review F4: result data must be in
        /// place before N5STA:=3 releases SINTRAN; completion is signalled after).
        /// Allows an attached ND-500 CPU / 5015 model to add result data.
        /// </summary>
        public event Action<uint, ushort> MessageProcessed;

        /// <summary>
        /// Raised for EVERY mailbox message the servicer picks up, with its message base address
        /// and MICFU, before the micro-function switch runs.
        /// </summary>
        /// <remarks>
        /// <para><b>Not a duplicate of <see cref="MessageProcessed"/></b></para>
        /// <see cref="MessageProcessed"/> is raised on the SERVED path, so a micro-function whose
        /// case returns early never reaches it - the start path (<c>3START</c>) is one such. This
        /// event fires at the same place as the MICFU tally, so the two always agree and a trace
        /// built from it can be used to reason about ORDER.
        ///
        /// Diagnostic only. It must never influence emulation, and nothing in the servicer reads
        /// its result. See standoff section 160 for the disagreement that prompted it.
        /// </remarks>
        public event Action<uint, ushort> MessageObserved;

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

        /// <summary>
        /// Ordered record of every inline-buffer copy attempt for MON 504B/511B/512B, including
        /// the ones that decline, and why.
        /// </summary>
        /// <remarks>
        /// This path has FIVE ways to do nothing and they are indistinguishable from outside: the
        /// MON is not in the inline set, the argument count or arrays are short, the byte count is
        /// zero or over 0o4000, <c>TryReadDataBytes</c> declines, or the resolved ABUFA is 0. In
        /// every one of them SINTRAN takes the inline arm anyway, reads whatever is already in the
        /// message and prints it - which is exactly the "structured garbage" symptom. A record that
        /// says WHICH is the difference between fixing this and guessing at it.
        /// </remarks>
        public readonly List<string> InlineBufferLog = new List<string>();

        /// <summary>Cap on <see cref="InlineBufferLog"/>.</summary>
        private const int InlineBufferLogMax = 128;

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

        private const uint DitTrapConfigFirstOffset = 0x96;

        /// <summary>
        /// Last offset of the DIT trap-configuration block inside a PCB (inclusive).
        /// </summary>
        private const uint DitTrapConfigLastOffset = 0xC7;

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
        public uint ObservedDitBase { get; private set; }

        /// <summary>
        /// Number of PHYSWR messages that entered the write handler.
        /// </summary>
        /// <remarks>
        /// The denominator for <see cref="PhysWrDeclined"/> and for
        /// <see cref="ObservedDitBase"/>. A count with no denominator cannot be checked against
        /// anything - the whole point of reporting these together is that
        /// <c>seen</c> vs <c>declined</c> vs the last offset separates "the write never arrived",
        /// "it arrived and could not be resolved" and "it resolved but the offset was outside the
        /// trap-config block", which are three different bugs with the same visible symptom
        /// (<c>ObservedDitBase</c> staying zero).
        /// </remarks>
        public int PhysWrSeen { get; private set; }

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
        /// Number of PHYSWR messages refused because the PST had no entry for their segment.
        /// </summary>
        public int PhysWrDeclined { get; private set; }

        /// <summary>
        /// Segment number carried by the most recent PHYSWR message.
        /// </summary>
        public ushort LastPhysWrSegment { get; private set; }

        /// <summary>
        /// Offset within the segment carried by the most recent PHYSWR message.
        /// </summary>
        public uint LastPhysWrOffset { get; private set; }

        /// <summary>
        /// Resolved ND-500 physical destination of the most recent PHYSWR that was not declined.
        /// </summary>
        public uint LastPhysWrDest { get; private set; }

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

        public Nd500MicrocodeServicer(IServicerHost host, Nd500Generation generation = Nd500Generation.ND500)
        {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            Generation = generation;
        }

        /// <summary>
        /// Emulator-side safety cap on the message-chain walk. The real microcode has
        /// no cap (a malformed chain would hang the CPU in MSG_NEXTL, which SINTRAN's
        /// watchdog would eventually notice); the emulator logs and stops instead.
        /// 64 = one full mailbox queue.
        /// </summary>
        private const int MaxChainLength = 64;

        /// <summary>
        /// R2: serializes the engine's public entry points (ProcessChain and the
        /// two stop answers). The real hardware is ONE microengine - activation
        /// handling and stop answers can never overlap; this lock reproduces
        /// that serialization for the ND500 threaded mode, where the activate
        /// runs on the ND-100 (IOX) thread while MON/trap stops answer on the
        /// CPU's run thread [D - emulator construct]. On the octobus path both
        /// callers are the CPU thread (DrainDoorbells at park + the sinks), so
        /// the lock is uncontended there. NOT a lock-ordering hazard vs the
        /// station's _mailboxLock: TryTakeSemaphore holds it only inside the
        /// call, and nobody calls into the servicer while holding it.
        /// </summary>
        private readonly object _engineLock = new object();

        /// <summary>The same lock, for the CPU's own thread; see <see cref="CpuND500.MessageLock"/>.</summary>
        internal object MessageLock => _engineLock;

        /// <summary>
        /// Which MON numbers this run has seen, and what the microcode owes each one.
        /// Reports the first sighting of every number and can summarise the run afterwards -
        /// see <see cref="Nd500MonRoleTracker"/>. Read it after a run to find out whether the
        /// run actually exercised any of our INFERRED or CLAIMED-UNUSED assumptions.
        /// </summary>
        public Nd500MonRoleTracker MonRoles { get; } = new Nd500MonRoleTracker();

        /// <summary>
        /// How many CONSECUTIVE 5ERANSWER declines of the SAME MICFU are reported as a livelock.
        /// 64 is far above any legitimate run of refusals (a generation-illegal MICFU gets probed
        /// once or twice) and far below the six-figure counts both real incidents reached.
        /// </summary>
        /// <remarks>
        /// <para><b>WHAT A SILENT RUN LICENSES, AND WHAT IT DOES NOT</b></para>
        /// This detector proves the absence of a TIGHT refusal loop. It does NOT prove the absence
        /// of a refusal loop. **Any serviced message resets the streak**, so a MICFU refused
        /// hundreds of times with ordinary traffic interleaved never trips it.
        /// <para><b>The case that made this worth writing down (2026-08-29)</b></para>
        /// The octobus lane answers a 3RMICV watchdog constantly. Any refusal loop there is
        /// therefore spread across serviced watchdogs and CANNOT reach 64 in a row - and "no
        /// decline storm" was reported to another session as a clean elimination when it was only
        /// ever an elimination of the tight case.
        /// <para><b>Use <see cref="DeclineTotals"/> as the denominator</b></para>
        /// A single number that can only be believed cannot be checked. The per-MICFU TOTAL decline
        /// count has no reset rule, so a large total beside a silent detector is exactly the
        /// interleaved loop this threshold cannot see.
        /// </remarks>
        private const int DeclineStormThreshold = 64;

        /// <summary>
        /// TOTAL 5ERANSWER declines per MICFU across the whole run - NO reset rule, unlike the
        /// consecutive streak. This is the denominator that makes a silent decline detector
        /// checkable: a big total here beside no storm report IS the interleaved refusal loop the
        /// threshold cannot see.
        /// </summary>
        private readonly int[] _declineTotals = new int[64];

        /// <summary>
        /// Per-MICFU total declines, named, or a line saying none were refused.
        /// </summary>
        public string DeclineTotals()
        {
            var sb = new System.Text.StringBuilder();
            int total = 0;
            for (int i = 0; i < _declineTotals.Length; i++)
            {
                if (_declineTotals[i] == 0) continue;
                total += _declineTotals[i];
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(System.Convert.ToString(i, 8)).Append("B:").Append(_declineTotals[i]);
            }
            return total == 0
                ? "no MICFU was ever answered 5ERANSWER in this run"
                : "declines by MICFU (TOTAL, not consecutive): " + sb
                  + "  -- a large total with NO storm report means the loop is INTERLEAVED, "
                  + "which the consecutive threshold cannot detect";
        }

        /// <summary>
        /// Every MICFU that was EVER dropped (answered 5ERANSWER = a message received from the ND-100
        /// but NOT processed), with its total count and the FIRST reason seen, or a line saying the
        /// stream was clean. The all-DOM-programs sweep prints this and asserts it is clean, to catch
        /// non-handled ND-100 -> ND-500 messages (the B12/B24 class). See <see cref="DroppedMessageMicfuCount"/>.
        /// </summary>
        public string MessageDeliveryReport()
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < _declineTotals.Length; i++)
            {
                if (_declineTotals[i] == 0) continue;
                if (sb.Length > 0) sb.Append("; ");
                sb.Append("MICFU 0o").Append(System.Convert.ToString(i, 8))
                  .Append(" (").Append(MicfuName((ushort)i)).Append(") dropped ")
                  .Append(_declineTotals[i]).Append("x, first reason: ")
                  .Append(i < _declineFirstReason.Length && _declineFirstReason[i] != null
                      ? _declineFirstReason[i] : "(none)");
            }
            return sb.Length == 0
                ? "MESSAGE DELIVERY CLEAN: every ND-100 -> ND-500 message was processed (none answered 5ERANSWER)"
                : "*** MESSAGES DROPPED (received but not processed - the B12/B24 class): " + sb;
        }

        /// <summary>The MICFU currently being declined in a row, or -1 when the last message was serviced.</summary>
        private int _lastDeclinedMicfu = -1;

        /// <summary>Length of the current unbroken run of declines of <see cref="_lastDeclinedMicfu"/>.</summary>
        private int _consecutiveDeclines;

        /// <summary>
        /// The most recent "... DECLINED ..." line, captured in <see cref="NoteMessage"/> and
        /// quoted in the storm report so it names the bug rather than the MICFU number.
        /// </summary>
        private string _lastDeclineReason;

        /// <summary>
        /// First 5ERANSWER reason seen for each MICFU, so the drop report and the drop SCREAM NAME
        /// what was dropped rather than just its number. Null until that MICFU is first dropped.
        /// </summary>
        private readonly string[] _declineFirstReason = new string[64];

        /// <summary>
        /// How many DISTINCT MICFUs were EVER answered 5ERANSWER (a message the ND-100 sent to the
        /// ND-500 that we did NOT process). The all-DOM-programs sweep asserts this is 0 to catch
        /// non-handled messages - the B12/B24 class, where an ND-100 -> ND-500 message's effect is
        /// silently dropped. See <see cref="MessageDeliveryReport"/> and the drop SCREAM below.
        /// </summary>
        public int DroppedMessageMicfuCount { get; private set; }

        /// <summary>
        /// ND500_MSGLOG=1 logs EVERY message to the ND-500 (sequence, MICFU + symbolic name, message
        /// address, and whether it was processed or dropped) through <c>host.ServicerLog</c>, so a
        /// whole run's ND-100 -> ND-500 message stream is visible. The DROP SCREAM is ALWAYS on,
        /// independent of this switch. [Ronny 2026-09-12: "log all messages to the 500 side ... AND
        /// SCREAM if there is unknown info not processed or a message is dropped."]
        /// </summary>
        private static readonly bool _msgLogAll = ResolveMsgLogAll();

        private static bool ResolveMsgLogAll()
        {
            string e = System.Environment.GetEnvironmentVariable("ND500_MSGLOG");
            return !string.IsNullOrEmpty(e) && e != "0";
        }

        /// <summary>
        /// RETROCORE_ND500_MONWIN_TRACE=1 arms a full shared-memory read+write trace for the duration
        /// of the forwarded 412B FSCNT connect (forward -> answer), so we can see EVERYTHING SINTRAN's
        /// connect handler touches in shared memory - the direct way to understand why it never writes
        /// seg9's growable index. [Ronny 2026-09-12] OFF by default (it captures a lot).
        /// </summary>
        private static readonly bool _monWinTraceEnabled = ResolveMonWinTrace();

        private static bool ResolveMonWinTrace()
        {
            string e = System.Environment.GetEnvironmentVariable("RETROCORE_ND500_MONWIN_TRACE");
            return !string.IsNullOrEmpty(e) && e != "0";
        }

        /// <summary>True while the MON-window MPM trace is armed for an in-flight 412B connect.</summary>
        private bool _monWinTraceArmed;

        /// <summary>Running count of ND-100 -> ND-500 messages seen, for the ND500_MSGLOG stream.</summary>
        private long _msgSeqForLog;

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
        /// Walk a message chain starting at <paramref name="firstMsgByteAddress"/> —
        /// the microcode's MSG_NEXTL loop (017442/017453/017455, pseudocode doc §3.2):
        /// service one message, follow the 32-bit LINK word at message offset 0,
        /// sentinel -1 terminates. [V flow; the LINK VALUE's interpretation as an
        /// ND-100 WORD address (same convention as MAR, high halfword first at
        /// offset 0) is INFERRED [D] — every live trace so far chains exactly one
        /// message (LINK = -1), so multi-message chains are test-covered only.]
        /// </summary>
        /// <returns>true when at least one message was executed and answered.</returns>
        /// <summary>How many queue walks ended early because a message had started a process.</summary>
        public long WalksStoppedAtExecutingCpu;

        public bool ProcessChain(uint firstMsgByteAddress)
        {
            lock (_engineLock)
            {
                return ProcessChainLocked(firstMsgByteAddress);
            }
        }

        private bool ProcessChainLocked(uint firstMsgByteAddress)
        {
            uint msgBase = firstMsgByteAddress;
            bool any = false;

            for (int n = 0; n < MaxChainLength; n++)
            {
                // Capture the LINK word (offset 0-1, hi/lo like every 32-bit message
                // field) BEFORE answering (octobus review F-oct-1): once N5STA:=3 is
                // visible, SINTRAN may free/relink the block, and on the octobus path
                // AnswerWritten interrupts per message while the walk continues.
                // Honesty note: the real microcode reads the link AFTER MSG_END
                // (MSG_NEXTL2 re-reads at the served message [V]) - capturing before
                // is an emulator safety choice with identical results for any chain
                // that is stable while queued.
                uint linkHi = host.ReadNd100Word(msgBase);
                uint linkLo = host.ReadNd100Word(msgBase + 2);
                uint link = (linkHi << 16) | linkLo;

                // READ THE NODE'S OWN FIELDS BEFORE SERVING IT, so the log records what the walk
                // FOUND rather than what serving it left behind. ProcessMessage writes N5STA
                // (WAITING, then ANSWER), so a reading taken afterwards can never show the value
                // that decided whether the node was ours.
                ushort visitSta = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N5STA * 2));
                ushort visitMicfu = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.MICFU * 2));

                // ONE MESSAGE AT A TIME ONCE A PROCESS EXECUTES. A message earlier in this walk
                // may have started a process. Serving the next one now is wrong whatever it is:
                // a start for another process would have to be refused, and a memory read or
                // write on behalf of another process (DMEMRD/DMEMWR, which load the named
                // process's context first, 015336) cannot switch the context under the process
                // that is about to execute - it went through the WRONG process's mapping and
                // handed SINTRAN another program's bytes. MEASURED 12-OCT-2026 with four CPUs
                // and four users starting together: "Illegal physical segment", "Fatal internal
                // system error", users hung. The message stays in the queue, untouched.
                if (ProcessHost != null && ProcessHost.WalkMustStopCpuIsExecuting())
                {
                    WalksStoppedAtExecutingCpu++;
                    return any;
                }

                bool served = ProcessMessage(msgBase);
                any |= served;

                // AND READ N5STA AGAIN AFTERWARDS, because `served` alone CANNOT tell the two
                // not-served cases apart - see NoteChainVisit.
                ushort afterSta = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N5STA * 2));

                NoteChainVisit(n, msgBase, visitSta, visitMicfu, link, served, afterSta);

                if (link == 0xFFFFFFFF)
                    return any; // -1 = end of chain [V microcode 017456-57]

                if (link == 0)
                {
                    // Emulator guard, NOT microcode behaviour: the microcode only
                    // tests -1; a zero link would chain to word address 0. SINTRAN
                    // zero-fills freed blocks, so treat 0 as a defect and stop.
#if DEBUG_DETAIL
                    host.ServicerLog($"MAILBOX chain @word 0x{msgBase >> 1:X6}: LINK=0 (not -1) - stopping walk (emulator guard)");
#endif
                    return any;
                }

                // Resolve the next block address TRANSPORT-SPECIFICALLY (generation seam): ND500 3022
                // = word<<1 (MAR); octobus = mpmStart + window-relative byte offset. [V 2026-07-21]
                msgBase = host.ResolveMailboxLink(link);
            }

#if DEBUG_DETAIL
            host.ServicerLog($"MAILBOX chain: walk exceeded {MaxChainLength} links - stopping (emulator guard, possible cycle)");
#endif
            return any;
        }

        /// <summary>
        /// The activate/answer engine (design doc Phase 4, minimal model).
        ///
        /// Byte/symbol-verified mechanics it reproduces (ND500-5MPM-MESSAGE-AND-ACTIVATION.md):
        ///  - the message lives in ND-100 memory at the given byte address (on ND500
        ///    the caller converts the 24-bit WORD-address MAR with &lt;&lt;1 - the ACT50 sequence)
        ///  - N5STA lifecycle: MSGN500(1) -> WAITING(2) while executing -> ANSWER(3) /
        ///    5ERANSWER(4); high bits (160000 oct) are power-fail flags and are PRESERVED
        ///  - the command executed is MICFU (message word offset 6)
        ///  - completion signalling stays with the HOST: ND500 sets STATUS finished and
        ///    raises level 12 gated by CONTROL bit 0 from the return value
        ///    (SetOperationComplete / CheckTriggerInterrupt); octobus acts on AnswerWritten.
        ///
        /// DELIBERATELY NOT modelled (not carved / not verified):
        ///  - per-MICFU result-field layouts (the FUNCS-side answer block at message
        ///    offsets 40B/41B/43B/46B/47B is written by SINTRAN code running on the
        ///    ND-100, NOT by the microcode) - subscribers can use MessageProcessed
        ///  - the interface lock is NOT released here: STATUS bit 5 means "ND-500
        ///    running", and the driver terminates (TERM5) when it needs the lock back
        /// </summary>
        /// <summary>
        /// Resolve the "physical / MMS / ND-100-side" address of a RESIRD/RESIWR block copy to an
        /// emulator BYTE address, the SAME way the target hardware's copy engine does:
        ///  - ND500 3022: the ND-100 side is a 24-bit WORD address (the microcode's TAG-OUT DMA
        ///    drives MAR, which is word-granular), so byte = addr &lt;&lt; 1.
        ///  - ND-5000 (octobus): the B30 copy microcode (RESIWR 015534-015560) loads the message
        ///    param straight into the block pointer (SC3/SC7) and ADACTs it as a BYTE address in the
        ///    5MPM window - NO shift. It is the same flat, byte-addressed window as the ND-500 side,
        ///    so it resolves via Nd500AddressBase exactly like srcNd500/destNd500 do. This is what
        ///    the microword CpuND5000UC does (MailboxCopyTests, byte-exact) - we follow that pattern
        ///    rather than hardcoding, so the two engines address memory identically.
        /// </summary>
        /// <remarks>
        /// PUBLIC because it is the SINGLE SOURCE OF TRUTH for the ND-100-side address
        /// convention of this transport. RIOM needs exactly the same rule (its
        /// &lt;ND-100 addr&gt; operand is produced by SINTRAN's CNVWADR, the same converter that
        /// produces the mailbox links), and Nd500CpuProcessBridge derives the CPU's mapping
        /// from this function instead of restating the ND500-vs-octobus rule a second time.
        /// </remarks>
        public uint ResolvePhysicalCopyAddress(uint addr)
            => Generation == Nd500Generation.ND500
                ? (addr << 1)
                : host.Nd500AddressBase + addr;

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
        private void PerformOctobusBlockCopy(uint msgBase, bool writeToNd500,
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
                if (ProcessHost != null
                    && ProcessHost.TryResolvePhysicalSegment(seg, aRaw, out uint resolved))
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
                    NoteMessage($"    SEGMENT-RELATIVE COPY UNRESOLVED seg={seg} off=0x{aRaw:X} "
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

        /// <param name="msgBase">Emulator BYTE address of the message block.</param>
        /// <returns>true when a message addressed to the ND-500 was executed and answered.</returns>

        /// <summary>
        /// Writes one 32-bit register into a process's own register block, big-endian halfword
        /// pair, and reports whether the block area base was known.
        /// </summary>
        /// <remarks>
        /// ONE definition, shared by 21B (3WREG, a whole window) and 17B (3DEPR, one register).
        /// The microcode shares it too - both reach the 011542 write helper with
        /// `DP = AM#23 + AM#25`, AM#23 carrying the base from control-store cell 007773B plus the
        /// process number. Keeping them separate is exactly how 3DEPR came to write LIVE
        /// registers while 3WREG wrote memory, so every deposit was silently discarded by the
        /// context load that 3START performs immediately afterwards.
        /// The Nd500AddressBase is folded in here: blockBase is an ND-500 PHYSICAL address while
        /// WriteNd100Word takes an ND-100 emulator byte address (see the 13B/14B copies, and
        /// memory nd500-address-spaces-cost-a-base).
        /// </remarks>
        /// <param name="x5cpu">Process number from the message (X5CPU).</param>
        /// <param name="regNum">0-based register-block index (0 = P).</param>
        /// <param name="value">The 32-bit value to store.</param>
        /// <returns>True when the register was stored; false when no block base is available.</returns>
        /// <summary>
        /// The three trap-enable cells in a 3WREG image, as " | TE r29=.. r33=.. r39=..", or
        /// "not in image" for each one the image does not cover.
        /// </summary>
        /// <remarks>
        /// Added 2026-09-18 for LINKER-B01 (T1.8). Registers 29, 33 and 39 land at context-block
        /// offsets 164B, 204B and 234B - the cells the microcode reads at process start
        /// (011576B-011603B) and that the context save/load (offsets 0..163B) never touches. The
        /// swapper's idx 10 fault path (1000043364) tests 164B bit 29 and 234B == 0 and, with MICFU
        /// 23B-26B, retries instead of paging in; LINKER hit that 10 times and got NO SUCH PAGE.
        /// These cells can only come from SINTRAN (3WREG/3DEPR), so the log has to say what SINTRAN
        /// sent for them.
        /// </remarks>
        private static string TrapEnableRegs(int firstReg, int regCount, ushort[] image)
        {
            var sb = new System.Text.StringBuilder(" | TE", 64);
            int[] regs = { 29, 33, 39 };
            for (int i = 0; i < regs.Length; i++)
            {
                int idx = regs[i] - firstReg;
                sb.Append(" r").Append(regs[i]).Append('=');
                if (idx >= 0 && idx < regCount && idx * 2 + 1 < image.Length)
                    sb.Append((((uint)image[idx * 2] << 16) | image[idx * 2 + 1]).ToString("X8"));
                else
                    sb.Append("not-in-image");
            }
            return sb.ToString();
        }

        private bool TryWriteProcessRegister(ushort x5cpu, int regNum, uint value)
        {
            uint areaBase = ContextBlockAreaBase;
            if (areaBase == 0 && !host.TryGetContextBlockAreaBase(out areaBase))
            {
                return false;
            }
            uint slot = host.Nd500AddressBase + areaBase + 0x100u + 0x100u * (uint)x5cpu
                        + (uint)(regNum * 4);
            host.WriteNd100Word(slot, (ushort)(value >> 16));
            host.WriteNd100Word(slot + 2, (ushort)value);
            return true;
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
        private bool TryResolvePhysicalSegmentAddress(uint physicalSegment, uint offsetInSegment,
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


        /// <summary>
        /// Counts trap stops so the two adjacent page faults at the same PC can be told apart:
        /// they carry no message between them, so without a sequence number a re-entered trap
        /// and a genuinely new instruction look identical in the log.
        /// </summary>
        private int _trapStopSeq;

        /// <summary>Cap on <see cref="MessageLog"/>, kept as a RING - see <see cref="NoteMessage"/>.</summary>
        private const int MessageLogMax = 400;

        /// <summary>
        /// Appends one line to <see cref="MessageLog"/>, dropping the OLDEST when full.
        /// </summary>
        /// <remarks>
        /// A RING, not a first-N cap. A `Count &lt; N` guard fills during the swapper's image
        /// delivery - dozens of 13B/14B copies before anything interesting - and then records
        /// nothing at all for PLACE-DOMAIN, which is where the failure is. Measured: the first
        /// version of this log held 128 entries and contained no PHYSWR answer whatsoever.
        /// Same trap as the diagnostic rings note: keep the MOST RECENT, because the event of
        /// interest is late.
        /// </remarks>
        /// <param name="line">The line to record.</param>
        private void NoteMessage(string line)
        {
            MessageLog.Add(line);
            if (MessageLog.Count > MessageLogMax)
            {
                MessageLog.RemoveAt(0);
            }

            // REMEMBER THE LAST DECLINE REASON, for the decline-storm report below.
            //
            // WHY THE REASON AND NOT JUST THE MICFU: both livelocks this week were MICFU 0o10.
            // Only the reason separates them - "unimplemented on ND500" from "bytes=0" - so a
            // report naming the number alone identifies the road and not the bug. Capturing it
            // here rather than at each decline site means the eight existing DECLINED messages
            // feed the storm report without being touched, and any new one does too for free.
            if (line != null && line.IndexOf("DECLINED", System.StringComparison.Ordinal) >= 0)
                _lastDeclineReason = line.Trim();
        }

        /// <summary>
        /// Every node the mailbox chain walk VISITS, whether or not it was served.
        /// </summary>
        /// <remarks>
        /// <para><b>The question it exists to answer</b></para>
        /// On the octobus lane <c>recover-domain</c> prints "&gt; Loading Swapper" and never
        /// returns, while the servicer's own message log shows only two message slots all run and
        /// a separate queue walk reports a third node carrying <c>MICFU=0o23</c> (3START). Those
        /// two accounts cannot both be complete, and the difference matters: a node VISITED AND
        /// DECLINED is a servicer defect, a node NEVER IN THE CHAIN is a SINTRAN-side or linking
        /// defect, and they need opposite fixes.
        /// <para>
        /// Nothing recorded that difference. <see cref="ProcessMessage"/> returns false without a
        /// trace when <c>N5STA</c> is not <c>ToNd500</c> - its only account of the decision is
        /// behind <c>DEBUG_DETAIL</c>, a compile-time flag no ordinary run defines. So a skipped
        /// node and an absent node produced identical output, and three separate attempts to tell
        /// them apart from the existing dumps produced three different wrong answers.
        /// </para>
        /// <para><b>A RING, and always on</b></para>
        /// Same reasoning as <see cref="MessageLog"/>: the interesting event is LATE, so a
        /// first-N cap fills with the healthy bring-up and records nothing of the stall. Kept
        /// unconditional rather than behind a switch because the whole point is that the failure
        /// leaves no trace by default - a diagnostic you have to enable in advance cannot catch
        /// the run you did not know would fail.
        /// </remarks>
        public readonly System.Collections.Generic.List<string> ChainVisitLog =
            new System.Collections.Generic.List<string>();

        /// <summary>Cap on <see cref="ChainVisitLog"/>, kept as a RING.</summary>
        private const int ChainVisitLogMax = 400;

        /// <summary>Nodes visited by the chain walk, in total, across the whole run.</summary>
        private int _chainNodesVisited;

        /// <summary>Nodes the walk visited that <see cref="ProcessMessage"/> did NOT serve.</summary>
        private int _chainNodesDeclined;

        /// <summary>
        /// Nodes ACCEPTED and left WAITING(2) for the started process's next stop to answer.
        /// </summary>
        /// <remarks>
        /// Counted separately from a refusal because the two look identical from
        /// <see cref="ProcessMessage"/>'s return value and mean opposite things. A run where this
        /// is non-zero and never falls back to zero has a process that was started and never
        /// stopped - which is a CPU-side stall, not a servicer one.
        /// </remarks>
        private int _chainNodesTakenPendingStop;

        /// <summary>
        /// Records one visited chain node.
        /// </summary>
        /// <param name="hop">Zero-based position in this walk.</param>
        /// <param name="msgBase">Byte address of the node.</param>
        /// <param name="sta">N5STA as READ BEFORE the node was served.</param>
        /// <param name="micfu">MICFU as read before the node was served.</param>
        /// <param name="link">The node's link word.</param>
        /// <param name="served">Whether <see cref="ProcessMessage"/> accepted it.</param>
        private void NoteChainVisit(
            int hop, uint msgBase, ushort sta, ushort micfu, uint link, bool served, ushort afterSta)
        {
            _chainNodesVisited++;
            if (!served)
                _chainNodesDeclined++;

            NoteChainNodeState(msgBase, sta, micfu);

            // `served` IS NOT ENOUGH, AND THE FIRST VERSION OF THIS LOG GOT IT WRONG.
            //
            // ProcessMessage returns FALSE for two OPPOSITE outcomes. One is a refusal. The other
            // is the 3START answer-at-stop model: when a ProcessHost takes the start, the servicer
            // deliberately leaves the message WAITING(2) and returns false meaning "nothing
            // ANSWERED yet" - the process's next stop answers it (see the StartProcess arm, "Return
            // FALSE = nothing ANSWERED"). Labelling that a refusal points the reader at the
            // servicer when the truth is that the CPU was started and never stopped.
            //
            // The machine's own state separates them, so ask it rather than guessing: read N5STA
            // again AFTER the call. A taken start has moved it to WAITING(2); a refusal leaves it
            // at ToNd500(1), untouched.
            string why;
            if (served)
            {
                why = "SERVED";
            }
            else if ((N5MessageStatus)(sta & 0x1FFF) != N5MessageStatus.ToNd500)
            {
                why = "SKIPPED - N5STA is not ToNd500(1), so this node is not addressed to us";
            }
            else if ((N5MessageStatus)(afterSta & 0x1FFF) == N5MessageStatus.Waiting)
            {
                _chainNodesTakenPendingStop++;
                why = "TAKEN - accepted and left WAITING(2) on purpose; it is answered by the "
                    + "process's next STOP, so if it never leaves WAITING the CPU never stopped";
            }
            else
            {
                why = $"REFUSED - it WAS ours and the servicer did not take it (N5STA still {afterSta:X4})";
            }

            ChainVisitLog.Add(
                $"hop {hop} @0x{msgBase:X8} N5STA={sta:X4} MICFU={micfu:X4} link=0x{link:X8} {why}");
            if (ChainVisitLog.Count > ChainVisitLogMax)
                ChainVisitLog.RemoveAt(0);
        }

        /// <summary>
        /// One-line census of the chain walk, plus the visit ring.
        /// </summary>
        /// <returns>A multi-line report for a harness transcript.</returns>
        /// <remarks>
        /// The counts come FIRST and are a pair on purpose: a single "nodes visited" number can
        /// only be believed, never checked. Visited-against-declined can be read against the
        /// servicer's own message count, and the three have to agree.
        /// </remarks>
        public string ChainWalkReport()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append("chain nodes visited: ").Append(_chainNodesVisited)
              .Append(", not-answered: ").Append(_chainNodesDeclined)
              .Append(" (of which TAKEN-pending-stop: ").Append(_chainNodesTakenPendingStop)
              .Append("), served: ").Append(_chainNodesVisited - _chainNodesDeclined);

            if (_chainNodesVisited == 0)
            {
                sb.Append(" - THE WALK NEVER RAN. No mailbox chain was walked at all, so every ")
                  .Append("statement below about which nodes were skipped is vacuous. Look at the ")
                  .Append("doorbell/activation path, not at the servicer.");
                return sb.ToString();
            }

            AppendChainNodeHistogram(sb);

            for (int i = 0; i < ChainVisitLog.Count; i++)
                sb.Append("\n  ").Append(ChainVisitLog[i]);

            return sb.ToString();
        }

        /// <summary>ABUFA - halfword offset of the inline user buffer in the message (140B).</summary>
        private const uint ABUFA_WORD_OFFSET = 0x60;   // 0o140

        /// <summary>
        /// X5PRO, "current process on this CPU": the process number while the CPU executes a
        /// process, -1 when it does not. Passed to the host, which owns the mailbox extension
        /// block. See <see cref="IServicerHost.WriteCurrentProcess"/>.
        /// </summary>
        public void WriteCurrentProcess(int processNumber) => host.WriteCurrentProcess(processNumber);

        /// <summary>See <see cref="IServicerHost.RequestQueueWalk"/>.</summary>
        public void RequestQueueWalk() => host.RequestQueueWalk();

        /// <summary>
        /// OCB_CLNUP (MICRO-5800-B30 025575-025604): a message whose N5STA is WAITING (2) goes
        /// back to MSGN500 (1), "for the ND-500", so the next queue walk serves it again. The
        /// power-fail bits above the state are kept.
        /// </summary>
        /// <returns>True when the message was WAITING and is now back in the queue.</returns>
        public bool RequeueWaitingMessage(uint msgByteAddress)
        {
            if (msgByteAddress == 0)
                return false;
            uint staAddress = msgByteAddress + (uint)(N5MessageOffsets.N5STA * 2);
            ushort sta = host.ReadNd100Word(staAddress);
            if ((sta & 0x1FFF) != 2)
                return false;
            host.WriteNd100Word(staAddress, (ushort)((sta & 0xE000) | 1));
            return true;
        }

        /// <summary>Microcode's documented ceiling for the inline buffer: 4000B bytes.</summary>
        private const int InlineBufferMaxBytes = 2048;   // 0o4000

        // ── PER-NODE STATE HISTOGRAM ───────────────────────────────────────────
        // WHY THIS EXISTS, AND WHAT IT FIXES ABOUT THE RING ABOVE.
        //
        // The ring answers "what was the chain doing at the end". It cannot answer "did this node
        // EVER hold state X", because it keeps only the last ChainVisitLogMax entries - and that
        // is exactly the question the octobus swapper standoff turned on (2026-08-28): the node at
        // SWPINFO sits at SWPPING(6) carrying 3SWMESS, and whether it ever passed through ANSWER(3)
        // decides whether SINTRAN's MSWSTART tail completed once and stalled on a LATER attempt, or
        // never completed at all. The run that raised the question visited 609 nodes and the ring
        // held 400, so the first ~50 walks - the only place the transition could be - were gone.
        //
        // A bigger ring is the wrong fix: it makes the blind spot smaller without removing it, and
        // the answer would still be "none of the visits I happened to keep". A histogram is
        // UNCAPPED and answers "ever" exactly, in fixed space. Same reasoning as the DMEMRD ends
        // below, arriving at a different shape because the question is different: DMEMRD needs the
        // onset and the tail of a sequence, this needs set membership over the whole run.
        //
        // Fixed slots, linear scan, no allocation and no dictionary: the chain has four nodes.
        // If a run ever exceeds the slots the overflow is REPORTED rather than silently dropped,
        // because a histogram that quietly stopped counting is worse than no histogram.
        private const int ChainNodeSlots = 8;

        /// <summary>Distinct node addresses seen by the walk, in first-seen order.</summary>
        private readonly uint[] _chainNodeAddr = new uint[ChainNodeSlots];

        /// <summary>Per node, how often each low N5STA value (0-15) was observed.</summary>
        private readonly int[,] _chainNodeStaCounts = new int[ChainNodeSlots, 16];

        /// <summary>Per node, observations whose N5STA fell outside 0-15.</summary>
        private readonly int[] _chainNodeStaOther = new int[ChainNodeSlots];

        /// <summary>Per node, the MICFU seen on its most recent visit.</summary>
        private readonly ushort[] _chainNodeLastMicfu = new ushort[ChainNodeSlots];

        /// <summary>How many node slots are in use.</summary>
        private int _chainNodeCount;

        /// <summary>Set when the walk saw more distinct nodes than there are slots.</summary>
        private bool _chainNodeSlotsOverflowed;

        /// <summary>
        /// Record one observation of a chain node's status, uncapped.
        /// </summary>
        /// <param name="msgBase">Byte address of the node.</param>
        /// <param name="sta">N5STA as read before the node was served.</param>
        /// <param name="micfu">MICFU as read before the node was served.</param>
        private void NoteChainNodeState(uint msgBase, ushort sta, ushort micfu)
        {
            int slot = -1;
            for (int i = 0; i < _chainNodeCount; i++)
            {
                if (_chainNodeAddr[i] == msgBase)
                {
                    slot = i;
                    break;
                }
            }

            if (slot < 0)
            {
                if (_chainNodeCount >= ChainNodeSlots)
                {
                    _chainNodeSlotsOverflowed = true;
                    return;
                }
                slot = _chainNodeCount++;
                _chainNodeAddr[slot] = msgBase;
            }

            _chainNodeLastMicfu[slot] = micfu;

            int value = sta & 0x1FFF;
            if (value < 16)
                _chainNodeStaCounts[slot, value]++;
            else
                _chainNodeStaOther[slot]++;
        }

        /// <summary>
        /// Name one N5STA value across BOTH status spaces that share the field.
        /// </summary>
        /// <param name="value">The masked N5STA value.</param>
        /// <returns>A short name, or the number when nothing claims it.</returns>
        /// <remarks>
        /// 0-4 are the ND-500 statuses the microcode understands. 5, 6, 7 and 0o15 are SINTRAN's
        /// OWN swapper states, written and read only on the ND-100 side - carved from
        /// MP-P2-N500.NPL, where SWPPING has three writers (133645, 134107, 145022, all into a
        /// process message) and PSWWAIT exactly one (135747 SWPD4, into SWMSG). Naming them here
        /// is what stops a reader seeing "N5STA=6" and hunting for a microcode arm that does not
        /// exist.
        /// </remarks>
        private static string ChainStatusName(int value)
        {
            switch (value)
            {
                case 0: return "free";
                case 1: return "ToNd500";
                case 2: return "WAITING";
                case 3: return "ANSWER";
                case 4: return "ERRANSWER";
                case 5: return "SWPWAIT(nd100)";
                case 6: return "SWPPING(nd100)";
                case 7: return "PSWWAIT(nd100)";
                case 13: return "PSW1WAIT(nd100)";
                default: return value.ToString();
            }
        }

        /// <summary>
        /// Render the per-node status histogram.
        /// </summary>
        /// <param name="sb">Destination.</param>
        private void AppendChainNodeHistogram(System.Text.StringBuilder sb)
        {
            sb.Append("\n  per-node N5STA histogram (UNCAPPED - this is what answers \"did it EVER\"):");
            for (int i = 0; i < _chainNodeCount; i++)
            {
                sb.Append("\n    @0x").Append(_chainNodeAddr[i].ToString("X8"))
                  .Append(" lastMICFU=0o")
                  .Append(System.Convert.ToString(_chainNodeLastMicfu[i], 8))
                  .Append(" :");

                int distinct = 0;
                for (int v = 0; v < 16; v++)
                {
                    int c = _chainNodeStaCounts[i, v];
                    if (c == 0)
                        continue;
                    distinct++;
                    sb.Append(' ').Append(ChainStatusName(v)).Append('=').Append(c);
                }
                if (_chainNodeStaOther[i] != 0)
                    sb.Append(" other=").Append(_chainNodeStaOther[i]);

                // A node observed in exactly ONE state for the whole run never moved. That is the
                // single most useful thing this histogram says, so it says it in words rather than
                // leaving the reader to notice a list of length one.
                if (distinct == 1 && _chainNodeStaOther[i] == 0)
                    sb.Append("   <- NEVER CHANGED for the whole run");
            }

            if (_chainNodeSlotsOverflowed)
            {
                sb.Append("\n    WARNING: more than ").Append(ChainNodeSlots)
                  .Append(" distinct nodes were walked, so some are MISSING from this histogram. ")
                  .Append("Raise ChainNodeSlots - do not read the list above as complete.");
            }
        }

        // ── DMEMRD ENDS ────────────────────────────────────────────────────────
        // Deliberately NOT a ring and NOT a first-N cap - both were wrong here before. A ring
        // holds the tail and cannot show the onset; a first-N cap fills during boot and never
        // reaches the failure. Keeping the first three AND the last three costs six slots and
        // answers both ends, and the COUNT says how much was skipped between them so the gap is
        // never mistaken for "that is all there was".
        private const int DmemrdEnds = 3;
        private readonly uint[] _dmemrdFirstSrc = new uint[DmemrdEnds];
        private readonly uint[] _dmemrdFirstDst = new uint[DmemrdEnds];
        private readonly ushort[] _dmemrdFirstLen = new ushort[DmemrdEnds];
        private readonly uint[] _dmemrdLastSrc = new uint[DmemrdEnds];
        private readonly uint[] _dmemrdLastDst = new uint[DmemrdEnds];
        private readonly ushort[] _dmemrdLastLen = new ushort[DmemrdEnds];
        private long _dmemrdCount;
        // Distinct source addresses seen, capped. If this stays at 1 across a six-figure count,
        // "stuck pointer" is settled without reading the ends at all.
        private uint _dmemrdFirstEverSrc;
        private bool _dmemrdAllSameSrc = true;

        /// <summary>Record one serviced ND500 DMEMRD. Six slots, no allocation, no growth.</summary>
        private void NoteDmemrd(uint src, uint dst, ushort len)
        {
            if (_dmemrdCount == 0) _dmemrdFirstEverSrc = src;
            else if (src != _dmemrdFirstEverSrc) _dmemrdAllSameSrc = false;

            if (_dmemrdCount < DmemrdEnds)
            {
                int i = (int)_dmemrdCount;
                _dmemrdFirstSrc[i] = src; _dmemrdFirstDst[i] = dst; _dmemrdFirstLen[i] = len;
            }
            // Rolling last-three: shift down, newest at the end.
            for (int i = 0; i < DmemrdEnds - 1; i++)
            {
                _dmemrdLastSrc[i] = _dmemrdLastSrc[i + 1];
                _dmemrdLastDst[i] = _dmemrdLastDst[i + 1];
                _dmemrdLastLen[i] = _dmemrdLastLen[i + 1];
            }
            _dmemrdLastSrc[DmemrdEnds - 1] = src;
            _dmemrdLastDst[DmemrdEnds - 1] = dst;
            _dmemrdLastLen[DmemrdEnds - 1] = len;
            _dmemrdCount++;
        }

        /// <summary>
        /// Whole-run DMEMRD report: how many, whether the source ever moved, and both ends.
        /// </summary>
        public string DmemrdReport()
        {
            if (_dmemrdCount == 0)
                return "DMEMRD (whole run): none serviced";

            var sb = new System.Text.StringBuilder(192);
            sb.Append("DMEMRD (whole run): ").Append(_dmemrdCount).Append(" serviced");
            sb.Append(_dmemrdAllSameSrc
                ? "  *** SOURCE NEVER MOVED - one address for every request ***"
                : "  source varies");
            int shown = (int)(_dmemrdCount < DmemrdEnds ? _dmemrdCount : DmemrdEnds);
            sb.Append(" | first:");
            for (int i = 0; i < shown; i++)
                sb.Append($" src=0x{_dmemrdFirstSrc[i]:X8}->dst=0x{_dmemrdFirstDst[i]:X8}/{_dmemrdFirstLen[i]}");
            if (_dmemrdCount > DmemrdEnds * 2)
                sb.Append(" | ...").Append(_dmemrdCount - DmemrdEnds * 2).Append(" not shown...");
            sb.Append(" | last:");
            int from = (int)(_dmemrdCount < DmemrdEnds ? DmemrdEnds - _dmemrdCount : 0);
            for (int i = from; i < DmemrdEnds; i++)
                sb.Append($" src=0x{_dmemrdLastSrc[i]:X8}->dst=0x{_dmemrdLastDst[i]:X8}/{_dmemrdLastLen[i]}");
            return sb.ToString();
        }

        /// <summary>Queued messages a walk reached that were assigned to another CPU and left alone.</summary>
        public long MessagesLeftForAnotherCpu;

        public bool ProcessMessage(uint msgBase)
        {
            uint staAddr = msgBase + (uint)(N5MessageOffsets.N5STA * 2);

            ushort sta = host.ReadNd100Word(staAddr);
            ushort staHighBits = (ushort)(sta & 0xE000); // power-fail flags (160000 oct), preserved
            if ((N5MessageStatus)(sta & 0x1FFF) != N5MessageStatus.ToNd500)
            {
#if DEBUG_DETAIL
                // Diagnostic: activate rang the doorbell but the block is not ours -
                // log the full decode anyway so a misaddressed/void message is visible.
                host.ServicerLog($"MAILBOX activate @word 0x{msgBase >> 1:X6}: NOT for ND-500 - {DecodeMailboxMessage(msgBase)}");
#endif
                return false; // nothing addressed to the ND-500
            }

            // ONLY A MESSAGE ASSIGNED TO THIS CPU.
            //
            // Every message carries, at word -6 (5CPUN, L07 symbol 177772B), the number of
            // the CPU SINTRAN assigned it to; SINTRAN writes it when it queues the message
            // (RP-P2-N500.NPL 127502, MP-P2-N500.NPL 133674). The microprogram compares it
            // with its own number before it takes the message (MSG_LINK3, MICRO-5800-B30
            // 015151-015154). A walk can reach another CPU's message because SINTRAN relinks
            // the queues while a CPU is walking: the microprogram walks under LOCK_QUE, this
            // servicer does not.
            //
            // MEASURED 12-OCT-2026 in nd100x, which had the same rule as this file had: of
            // 430 messages three were taken by the wrong CPU - the swapper's 3MONCO,
            // 5CPUN = 1, by CPUs 2, 3 and 4 - and users 2, 3 and 4 hung.
            //
            // NOT MODELLED: with different numbers the microprogram goes on (015155-015174)
            // to look at the message flags and at the other CPU, and can take the message
            // over by writing its own number into 5CPUN. SINTRAN balances the CPUs itself
            // when it queues (RP-P2-N500.NPL 127413-127450). A 5CPUN of 0 is "not assigned"
            // and is taken as before; none was seen.
            {
                int myCpu = host.MailboxCpuNumber;
                if (myCpu != 0 && msgBase >= 12)
                {
                    ushort assigned = host.ReadNd100Word(msgBase - 12);
                    if (assigned != 0 && assigned != myCpu)
                    {
                        MessagesLeftForAnotherCpu++;
                        return false;
                    }
                }
            }

            // EVERY MESSAGE THE SERVICER ACCEPTS (2026-08-24), in arrival order.
            //
            // The macro lane receives ONE 3WREG (P=4); the microword lane receives a SECOND one
            // during LOAD-SWAPPER carrying P=0x08000004, which is what its 3START then reads.
            // Same SINTRAN, same pack - so OUR side of the load-swapper conversation must differ
            // from what SINTRAN expects, and it answers us differently as a result.
            //
            // Comparing VALUES has taken this as far as it goes; the sequences have to be
            // compared instead. These fields are deliberately the same ones the microword load
            // log prints on its EV ACTIVATE lines (MICFU, X5CPU, STOPR, the message address), so
            // the two lanes can be diffed line for line. NOTE the microword log prints MICFU in
            // HEX - 0011=21B 3WREG, 0013=23B 3START, 0014=24B 3MONC, 0019=31B PHYSWR.
            {
                ushort traceMicfu = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.MICFU * 2));

                ushort traceX5Cpu = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.X5CPU * 2));
                ushort traceStopr = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.STOPR * 2));
                NoteMessage(
                    $"MICFU={traceMicfu:X4} X5CPU={traceX5Cpu} STOPR={traceStopr:X4} "
                    + $"msgByte=0x{msgBase:X8}");
            }

#if DEBUG_DETAIL
            // Decoded RECEIVE trace: exactly what nd-500-mon/SINTRAN sent us
            host.ServicerLog($"MAILBOX RECV @word 0x{msgBase >> 1:X6}: {DecodeMailboxMessage(msgBase)}");
#endif

            ushort micfu = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.MICFU * 2));

            // THE MICROCODE'S OWN MESSAGES. On the microword round the process activations are
            // claimed by the CPU's IDLE poll and run by MSG_START / MSG_CONMC / MSG_CONWR - the
            // walk must not take them first (see MicrocodeOwnsProcessActivations). Counted as
            // SEEN so the ladder's startSeen/restartsSeen still say "SINTRAN sent it".
            if (MicrocodeOwnsProcessActivations && IsProcessActivationMicfu(micfu))
            {
                ActivationsLeftToMicrocode++;
                if (micfu == (ushort)N5MicroFunction.MonitorCallContinue || micfu == (ushort)N5MicroFunction.WaitMonitorCall)
                    MonitorCallRestartsSeen++;
                else
                {
                    StartMessagesSeen++;
                    LastStartMicfu = micfu;
                    LastStartMsgBase = msgBase;
                }
                NoteMessage($"  left to the microcode: MICFU={System.Convert.ToString(micfu, 8)}B @0x{msgBase:X8} stays ToNd500 for the IDLE poll");
                return false;
            }

            // Mark "in process" while executing (WAITING=2)
            host.WriteNd100Word(staAddr, (ushort)(staHighBits | (ushort)N5MessageStatus.Waiting));

            // DIAGNOSTIC: tally EVERY message here, at the single point where micfu is known and
            // before the switch. Counting after the switch missed every micro-function whose case
            // returns early - the start path does exactly that, so 23B starts were invisible in
            // the tally even though startSeen said one had arrived.
            if (micfu < MicfuHistogramSize)
                _micfuCounts[micfu]++;
            MessagesProcessed++;

            // DIAGNOSTIC ORDER HOOK, fired at the SAME point as the tally above and for the same
            // reason [standoff section 160]. <see cref="MessageProcessed"/> is raised on the served
            // path, so any micro-function whose case returns early never reaches it - the start
            // path does exactly that. The visible result was two instruments disagreeing about one
            // run: the tally reported 23B:1 24B:1, while the MICFU trace built from
            // MessageProcessed contained no 3START and no 3MONCO at all.
            //
            // That is not a wrong number in either - it is two different questions ("what was
            // serviced" vs "what was served") printed under headings that both read as "what
            // happened". The cost was concrete: the ORDER of 3START against the twelve DIT writes
            // is what decides whether a zero THA at start time is a missing load or simply too
            // early, and that ordering was unrecoverable because the entries were absent by
            // construction rather than by accident.
            //
            // Subscribers to this see EVERY message with its MICFU, in arrival order, whatever the
            // switch below does with it. Diagnostic only - never drives emulation.
            MessageObserved?.Invoke(msgBase, micfu);

            // Execute MICFU. The state transitions are verified; the per-command work
            // is a model hook (MessageProcessed) until the ND-500 CPU side exists.
            bool understood;
            switch ((N5MicroFunction)micfu)
            {
                case N5MicroFunction.DataMemoryRead:     // 0o10 DMEMRD - READ  (target A -> buffer B)
                case N5MicroFunction.PhysicalRead:       // 0o30 PHYSRD - READ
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
                        PerformOctobusBlockCopy(msgBase, writeToNd500: false,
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
                        if (!TryResolvePhysicalSegmentAddress(prSeg, prOffset, out uint prSrcNd500))
                        {
                            NoteMessage($"    PHYSRD seg={prSeg} DECLINED - no PST entry");
                            understood = false;
                            break;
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
                            understood = false;
                            break;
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
                            understood = true;   // explicit: the hardware ANSWERS a zero-length transfer
                            break;
                        }

                        if (ProcessHost == null || drDst == 0
                            || drBytes > InlineBufferMaxBytes)
                        {
                            // Decline rather than guess. A silently wrong buffer changes the
                            // program's CONTROL FLOW, not just its text - measured on the inline
                            // path - so an unserviceable request must stay visibly unserviced.
                            NoteMessage($"    DMEMRD DECLINED src=0x{drSrc:X8} dst=0x{drDst:X8} bytes={drBytes}");
                            understood = false;
                            break;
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
                        NoteDmemrd(drSrc, drDst, drBytes);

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
                                understood = false;
                                break;
                            }
                            NoteMessage($"    DMEMRD src=0x{drSrc:X8} bytes={drBytes} - data read FAILED");
                            understood = false;
                            break;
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
                    break;
                case N5MicroFunction.DataMemoryWrite:    // 0o11 DMEMWR - WRITE (buffer B -> target A)
                case N5MicroFunction.PhysicalWrite:      // 0o31 PHYSWR - WRITE
                case N5MicroFunction.InstructionMemoryWrite: // 0o35 IMEMWR - WRITE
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
                        PerformOctobusBlockCopy(msgBase, writeToNd500: true,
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
                                understood = false;
                                break;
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
                                understood = true;   // explicit: the hardware ANSWERS a zero-length transfer
                                break;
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
                                understood = false;
                                break;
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
                                    understood = false;
                                    break;
                                }
                                NoteMessage("    DMEMWR data write FAILED bytes=" + dwBytes);
                                understood = false;
                                break;
                            }

                            // The address and the first byte are in the note on purpose: corpus707
                            // needed a second run just to learn WHERE a one-byte write went.
                            NoteMessage($"    DMEMWR -> ND500 logical 0x{dwDst:X8} bytes={dwBytes}"
                                + $" first=0x{dwBuf[0]:X2} from 0x{dwSrc:X8}");
                            understood = true;
                            break;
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

                        if (!TryResolvePhysicalSegmentAddress(pwSeg, pwOffset, out uint pwDestNd500))
                        {
                            PhysWrDeclined++;
                            NoteMessage($"    PHYSWR seg={pwSeg} DECLINED - no PST entry");
                            understood = false;
                            break;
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
                        if (pwOffset >= DitTrapConfigFirstOffset && pwOffset <= DitTrapConfigLastOffset
                            && pwDestNd500 >= pwOffset)
                        {
                            ObservedDitBase = pwDestNd500 - pwOffset;
                        }

                        {
                            NoteMessage(
                                $"    PHYSWR seg={pwSeg} off=0x{pwOffset:X} bytes={pwBytes} "
                                + $"src=0x{pwSrc:X8} -> ND500 phys 0x{pwDestNd500:X8}");
                        }
                        understood = true;
                    }
                    break;
                case N5MicroFunction.ResidentRead:
                {
                    // Octobus/B30: RESIRD copies the ND-500 side (addrA) into the buffer (addrB) - a
                    // READ. The ND500 per-side src/dest split below is the 3022 convention.
                    if (Generation != Nd500Generation.ND500)
                    {
                        PerformOctobusBlockCopy(msgBase, writeToNd500: false);
                        understood = true;
                        break;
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
                    understood = true;
                    break;
                }
                case N5MicroFunction.ResidentWrite:
                {
                    // Octobus/B30: RESIWR copies the buffer (addrB) into the ND-500 side (addrA) - a
                    // WRITE; route through the shared engine so the whole family is one path.
                    if (Generation != Nd500Generation.ND500)
                    {
                        PerformOctobusBlockCopy(msgBase, writeToNd500: true);
                        understood = true;
                        break;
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
                    understood = true;
                    break;
                }
                case N5MicroFunction.CacheControl:
                    // 12B: the emulator has no ND-500 caches - the microcode's conditional
                    // cache clears are a no-op here; answering ANSWER(3) is the MSG_END
                    // behaviour the real microcode shows (B30 @015640).
                    understood = true;
                    break;
                case N5MicroFunction.StartProcessZero:
                    // 22B MSG_STARTP0: start process 0 (the swapper). Answered synthetically like the
                    // microcode's MSG_END; the CPU is NOT started here.
                    //
                    // [D4 carve 2026-07-19, VERIFIED in the boot harness: on THIS SINTRAN-L image the
                    //  swapper is NOT started via the ND500 21B(image)+22B(start) mailbox sequence.
                    //  PLACE-DOMAIN drives "> Loading Control Store" + "> Loading Swapper" through the
                    //  MICRO-CLOCK / control-store path (LCON5 ctrl 0x20/0x24, STATUS
                    //  ND500MicroClockStopped 0x0200) with NO 22B StartProcessZero observed - i.e. the
                    //  swapper is 128-bit control-store microcode started by the micro clock (the 5800
                    //  provisioning), which the functional CpuND500 macro-interpreter cannot execute.
                    //  Routing 22B to ProcessHost.OnStartProcess (like 23B) was TRIED TWICE and reverted:
                    //  it is the correct wiring for a GENUINE ND500-500 image (21B stashes P, 22B
                    //  starts) but is never exercised on this image. See
                    //  ND500-D4-RUN-BLOCKER-FINDING-2026-07-19.md section 8/9.]
                    understood = true;
                    break;
                case N5MicroFunction.ReadMicroVersion:
                    // 3RMICV answers TWO halfwords [V microcode 015332-015334]:
                    // version -> msg HW 7 (N500A slot), CPU-parameter -> msg HW 10B.
                    // SINTRAN's RMVER consumes the version (ND500 images self-report
                    // 10509/10609; the 5800 image 027232B); the second halfword is
                    // unconsumed by SINTRAN (carver R5) but written like the microcode
                    // does. Version source = the loaded control store (S0 review F3) -
                    // the host updates MicroVersion at CS load/micro-start.
                    //
                    // ── THE IN-IMAGE LOCATION IS NOW PINNED (2026-09-28, plan item 9.6). This
                    // used to read "the exact in-image location per generation is not yet pinned,
                    // so the property default (027232B) stands until it is". It is CONTROL-STORE
                    // WORD 0, PART CS0 - ControlStore.Arg[0].
                    //
                    // Verified against the image bytes: CONT-STORE-10611.DATA word 0 is PACKED18,
                    // CS8 first - 0000 0000 0000 000C 7000 9000 0000 0198 2973 - so part 0 is
                    // 0x2973 = 10611 decimal = 24563B, THE IMAGE'S OWN NAME. That is the numbering
                    // family RMVER expects per the line above, ControlStore's own remark calls
                    // Arg[0] the assembler identifier stamp, and the CS-load path in NDBusND500IF
                    // already prints it as "word0 CS0 (version)".
                    //
                    // SO ON THE MICROWORD LANE WITH 10611 LOADED THIS REPORTS THE WRONG MACHINE'S
                    // VERSION: the default 0x2E9A is 11930 = 027232B, which the line above names as
                    // the 5800 image's. The right answer, 10611, is in the loaded store.
                    //
                    // NOT CHANGED HERE: the servicer holds no control-store handle, so reading it
                    // needs a host accessor like TryGetContextBlockAreaBase, and what RMVER does
                    // with a changed version is boot-path behaviour on the env-gated lane. Add the
                    // accessor, prefer the store, and keep the property as the operator override -
                    // MicroVersionExplicit already exists for exactly that.
                    host.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.N500A * 2), MicroVersion);
                    host.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.N500A_LO * 2), CpuParameter);
                    understood = true;
                    break;

                case N5MicroFunction.MessageToSwapper:  // 05  = 3SWMESS
                case N5MicroFunction.FileTransfer:      // 27B = 3FITRNSF
                    // Dropped codes on the 5800: MSG_ILLEG in BOTH listings (B30
                    // @015225+5/015253, A30 equivalents) and SINTRAN never transmits
                    // them there (carver R4). On ND500 the SINTRAN SENDER is the
                    // authority (no ND500 CS image available) - keep accepting,
                    // exactly the pre-S1 behaviour (S0 review F1).
                    understood = Generation == Nd500Generation.ND500;
                    break;

                case N5MicroFunction.RegisterWrite: // 21B = 3WREG
                {
                    // SINTRAN loading process 0's initial register context (incl. P =
                    // the swapper entry point) after placing the image - the
                    // LOAD-SWAPPER blocker (catalog 7c/7d; Micro Program Guide 13.13).
                    // ND500-only: MSG_ILLEG in both 5800 listings (B30 @015245,
                    // A30 @014261) -> the ND-5000 answers 5ERANSWER like the hardware.
                    if (Generation != Nd500Generation.ND500)
                    {
                        understood = false;
                        break;
                    }

                    ushort firstReg = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N500A * 2));    // word 7
                    ushort regCount = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N500A_LO * 2)); // 10B
                    ushort srcHi = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.STOPR * 2));       // 11B
                    ushort srcLo = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.NUMPA * 2));       // 12B
                    uint srcByte = (((uint)srcHi << 16) | srcLo) << 1; // ND-100 word addr -> byte
#if DEBUG_DETAIL
                    // The live-run ask (catalog 7c): log offsets 10B-12B to pin the
                    // register count and source address on a real 21B.
                    host.ServicerLog($"MAILBOX 21B RegisterWrite(3WREG): firstReg={firstReg} count={regCount} "
                        + $"src ND100 word 0x{((uint)srcHi << 16) | srcLo:X6}; image[0..7]={DumpWords(srcByte, 8)}");
#endif
                    // Sanity cap: the ND-500 register file is small - a corrupt count
                    // must not copy megabytes into the stash. 64 registers is far
                    // above any real register-file window.
                    if (regCount > 64)
                    {
                        understood = false;
                        break;
                    }

                    // Capture RAW: 2 ND-100 words per register, high halfword first,
                    // is INFERRED (not byte-proven) - so the stash keeps the exact
                    // word stream and R1's CpuND500 wiring interprets it as the
                    // process-0 startup context. Rare-path allocation (once per load).
                    var image = new ushort[regCount * 2];
                    for (int i = 0; i < image.Length; i++)
                    {
                        image[i] = host.ReadNd100Word(srcByte + (uint)(i * 2));
                    }
                    ProcessZeroFirstRegister = firstReg;
                    ProcessZeroRegisterImage = image;

                    // ...AND WRITE IT INTO THE PROCESS'S OWN REGISTER BLOCK, which is what the
                    // microcode does (2026-08-24, measured).
                    //
                    // The two fields above are a SINGLE global slot, so every 3WREG overwrites the
                    // last one and a later start reads whichever image happened to arrive most
                    // recently - regardless of which process is starting. The microcode has no
                    // such slot: 011527/011542 compute `DP = AM#23 + AM#25`, where AM#23 is the
                    // base from control-store cell 007773B PLUS the process number shifted in, so
                    // each image lands in ITS OWN block. Measured on the microword lane, a 3WREG
                    // for X5CPU=1 wrote:
                    //
                    //   Wr D la=00025200 ph=00025200 w=4 val=08000004 [paging-off] CS=11544
                    //   Wr D la=00025204 w=4 val=00000000
                    //   Wr D la=00025208 w=4 val=00000000
                    //
                    // - the P slot of block 1 (0x25000 + 0x100 + 0x100*1), stepping 4 bytes per
                    // 32-bit register, written by 011544B the register-block write helper. So the
                    // block is not something SINTRAN fills by other means and not something only
                    // a context SAVE produces: 3WREG fills it, and 3START then loads it back.
                    // Doing the same here is what lets StartProcessFromContextBlock work for
                    // every process instead of one global image serving them all.
                    uint blockAreaBase = ContextBlockAreaBase;
                    if (blockAreaBase == 0 && host.TryGetContextBlockAreaBase(out uint patchedBlockBase))
                    {
                        blockAreaBase = patchedBlockBase;
                    }
                    if (blockAreaBase != 0)
                    {
                        ushort wregX5Cpu = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.X5CPU * 2));
                        uint blockBase = blockAreaBase + 0x100u + 0x100u * (uint)wregX5Cpu;
                        for (int r = 0; r < regCount; r++)
                        {
                            // Same packing the stash uses: 2 ND-100 words per register, HIGH
                            // halfword first - proven by ST1 and PS matching the microword lane's
                            // block exactly (0x00000002 and 0x48480003).
                            uint value = ((uint)image[r * 2] << 16) | image[r * 2 + 1];
                            TryWriteProcessRegister(wregX5Cpu, firstReg + r, value);
                        }
                        LastRegisterBlockWriteReport =
                            $"3WREG -> block 0x{blockBase:X8} X5CPU={wregX5Cpu} firstReg={firstReg} count={regCount}";

                        // EVERY 3WREG, not just the last (2026-08-24). The macro lane writes
                        // P=4 into the block while the microword lane writes 0x08000004, and
                        // the two candidate explanations - SINTRAN sends a different image per
                        // lane, or it sends SEVERAL and we apply the wrong one - are told apart
                        // only by seeing them all. P is register 0, so its halfword pair is
                        // image[0]/image[1] whenever firstReg is 0.
                        if (RegisterWriteLog.Count < 256)
                        {
                            uint pValue = (firstReg == 0 && image.Length >= 2)
                                ? (((uint)image[0] << 16) | image[1])
                                : 0u;
                            // THE SOURCE WINDOW, two words either side (2026-08-24).
                            // The microword lane's 3WREG writes P=0x08000004 into the block;
                            // ours writes 0x00000004 from the same message. The difference is
                            // exactly the HIGH halfword - we see [0x0000, 0x0004] where the
                            // machine gets [0x0800, 0x0004] - which is the signature of reading
                            // the halfword stream ONE WORD OFF, not of a different image.
                            // Printing the neighbourhood says which direction, instead of me
                            // guessing and adding an off-by-one that happens to fit.
                            var win = new System.Text.StringBuilder();
                            for (int k = -2; k <= 5; k++)
                            {
                                if (k == 0) win.Append("| ");
                                win.Append(host.ReadNd100Word((uint)((long)srcByte + k * 2)).ToString("X4"));
                                win.Append(' ');
                            }
                            RegisterWriteLog.Add(
                                $"3WREG X5CPU={wregX5Cpu} firstReg={firstReg} count={regCount} "
                                + $"src=0x{((uint)srcHi << 16) | srcLo:X6} srcByte=0x{srcByte:X8} "
                                + $"-> block 0x{blockBase:X8}"
                                + (firstReg == 0 ? $" P=0x{pValue:X8}" : " (P not in image)")
                                + $" | words[-2..+5]: {win}"
                                + TrapEnableRegs(firstReg, regCount, image));
                        }
                    }
                    else
                    {
                        LastRegisterBlockWriteReport =
                            "3WREG -> NO register block (no context-block area base available)";
                    }
                    understood = true;
                    break;
                }

                case N5MicroFunction.RegisterRead: // 20B = 3RREG
                {
                    // The read twin of 21B (S0 review F2); layout INFERRED as the
                    // mirror: firstReg@7, count@10B, 32-bit ND-100 DEST addr@11B-12B.
                    // ND500-only (MSG_ILLEG in both 5800 listings, B30 @015244).
                    // R1 (Task #14): when a real CpuND500 is attached (ProcessHost set
                    // by AttachRealCpu) read each register LIVE from the register file;
                    // otherwise fall back to the stashed 21B image (pre-CPU behaviour):
                    // serve it where the ranges overlap, zeros elsewhere.
                    if (Generation != Nd500Generation.ND500)
                    {
                        understood = false;
                        break;
                    }

                    ushort firstReg = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N500A * 2));    // word 7
                    ushort regCount = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N500A_LO * 2)); // 10B
                    ushort destHi = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.STOPR * 2));      // 11B
                    ushort destLo = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.NUMPA * 2));      // 12B
                    uint destByte = (((uint)destHi << 16) | destLo) << 1; // ND-100 word addr -> byte
                    // The live register file belongs to ONE process. Read it only when the message
                    // names that process; otherwise fall to the stash rather than answer process
                    // 1's examine with process 2's registers. NEVER switch processes here: a 3RREG
                    // for the NEW process arrives before its 3START, while the swapper is parked,
                    // and switching then (measured 2026-09-22, link run 9) loaded the new process's
                    // block early, and its first page fault at the domain entry was refused
                    // (took=False) - the CPU stopped CRASHED at 0xB0013B41.
                    bool liveRead = ProcessHost != null
                        && ProcessHost.IsLoadedProcess(host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.X5CPU * 2)));
#if DEBUG_DETAIL
                    host.ServicerLog($"MAILBOX 20B RegisterRead(3RREG): firstReg={firstReg} count={regCount} "
                        + $"dest ND100 word 0x{((uint)destHi << 16) | destLo:X6} src={(liveRead ? "live CPU" : "21B stash")}");
#endif
                    if (regCount > 64)
                    {
                        understood = false;
                        break;
                    }

                    // One register per iteration = 2 ND-100 words (4 bytes), HIGH halfword first
                    // (mirrors the 21B stash width). Compose a 32-bit value from the live CPU or the
                    // stash, then split it - so the wire layout is identical either way.
                    for (int r = 0; r < regCount; r++)
                    {
                        int regNum = firstReg + r;
                        uint value = 0;

                        // Prefer the live register file when a CPU is attached; ProcessHost is null
                        // (or OnExamineRegister returns false) when it is not, and we fall through to
                        // the stash overlay below.
                        if (!(liveRead && ProcessHost.OnExamineRegister(regNum, out value)))
                        {
                            value = 0;
                            if (ProcessZeroRegisterImage != null && ProcessZeroFirstRegister.HasValue)
                            {
                                int baseIdx = (regNum - ProcessZeroFirstRegister.Value) * 2;
                                if (baseIdx >= 0 && baseIdx + 1 < ProcessZeroRegisterImage.Length)
                                    value = ((uint)ProcessZeroRegisterImage[baseIdx] << 16)
                                          | ProcessZeroRegisterImage[baseIdx + 1];
                            }
                        }

                        host.WriteNd100Word(destByte + (uint)(r * 4), (ushort)(value >> 16));       // high halfword
                        host.WriteNd100Word(destByte + (uint)(r * 4 + 2), (ushort)(value & 0xFFFF)); // low halfword
                    }
                    understood = true;
                    break;
                }

                case N5MicroFunction.DepositRegister:   // 17B = 3DEPR (write one register)
                case N5MicroFunction.ExamineRegister:   // 16B = 3EXAR (read one register)
                {
                    // Register examine/deposit FAMILY member (single register), twin pair.
                    // CARVE 2026-07-19 (ND500-MAILBOX-MESSAGE-CATALOG.md 7c/7c-bis): SINTRAN's
                    // N5XXC dispatch treats these as QUEUE-ONLY (no ND-100 post-processing,
                    // MICFU not rewritten); the answer needs only ANSWER(3) vs 5ERANSWER(4),
                    // with NO data read-back required on the DEPOSIT path (same rule as the
                    // 21B 3WREG block-write twin). ND500-500 family: MSG_ILLEG on the 5800
                    // B30 image (direct B30 proof exists for the 21B twin; 16B/17B are the
                    // same register family and absent from the B30 dispatch table), so match
                    // that generational split - answer 5ERANSWER on the ND-5000, ANSWER on
                    // ND500. This closes the D4 post-CS-load blocker: 17B was previously
                    // falling to the default case -> 5ERANSWER -> SINTRAN's ND-500 bring-up
                    // could not advance and re-sent the whole cache/21B/17B/watchdog cycle.
                    if (Generation != Nd500Generation.ND500)
                    {
                        understood = false;
                        break;
                    }

                    // FIELD LAYOUT, pinned from a live SINTRAN III L trace 2026-07-27:
                    //   word 7      = 0-based ND-500 register-block index
                    //   words 8/9   = 32-bit value, HIGH halfword first
                    // The three deposits SINTRAN sends immediately before the 21B image and
                    // the 23B swapper start decode as
                    //   reg  0 (P)    := 0x08000004   <- exactly SwapperEntry
                    //   reg 16 (ST1)  := 0x00000002
                    //   reg 33 (MTE1) := 0x08000000
                    // Register 0 landing precisely on the swapper entry point is what
                    // corroborates the placement. This previously ACKed and DISCARDED the
                    // payload, so ST1 and MTE1 reached nothing.
                    ushort depReg = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N500A * 2));
                    uint depValue =
                        ((uint)host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N500A_LO * 2)) << 16)
                        | host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.STOPR * 2));

                    if (micfu == (ushort)N5MicroFunction.DepositRegister)
                    {
                        // No host = no register file to write; the message is still answered
                        // (SINTRAN's gate is the answer, not the effect), but say so rather
                        // than pretending it landed.
                        // LIVE ONLY WHEN THE MESSAGE NAMES THE LOADED PROCESS. SINTRAN deposits P, ST1
                        // and MTE1 for a NEW process before its 3START; with another user's process
                        // loaded and parked, writing those into the live file put the new process's
                        // entry P into the parked one, which then resumed from it. The register
                        // block write below is what the start reads, and it honours the name.
                        bool applied = ProcessHost != null
                            && ProcessHost.IsLoadedProcess(host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.X5CPU * 2)))
                            && ProcessHost.OnDepositRegister(depReg, depValue);

                        // ...AND INTO THE PROCESS'S REGISTER BLOCK, which is what the microcode
                        // does (2026-08-24, measured). 3DEPR at 011533B goes through the SAME
                        // 011542 write helper as 3WREG, so a deposit lands in memory - visible on
                        // the microword lane as the second write to the swapper's P slot:
                        //     Wr D la=00025100 w=4 val=08000004 CS=11544 t=164501
                        // which is precisely what its 3START then reads back at t=165024.
                        //
                        // Depositing ONLY into the live registers (OnDepositRegister above) is
                        // useless before a start: 3START loads the whole context block over the
                        // top of them, so the deposited value is discarded. Measured on the macro
                        // lane, SINTRAN sends 3WREG(P=4), 3RREG, then THREE 3DEPRs for registers
                        // 4, 2 and 0 - register 0 being P - and only then 3START. Without this
                        // the start ran from P=4 instead of the deposited 0x08000004.
                        ushort depX5Cpu = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.X5CPU * 2));
                        bool stored = TryWriteProcessRegister(depX5Cpu, depReg, depValue);
                        if (RegisterWriteLog.Count < 256)
                        {
                            RegisterWriteLog.Add(
                                $"3DEPR X5CPU={depX5Cpu} reg={depReg} value=0x{depValue:X8} "
                                + (stored ? "-> block" : "-> NO BLOCK (no area base)")
                                + (applied ? " + live" : " (no host)"));
                        }
                        LastDepositRegister = depReg;
                        LastDepositValue = depValue;
                        LastDepositApplied = applied;
                        host.ServicerLog($"MAILBOX 17B DEPRG: reg {depReg} (0x{depReg:X2}) := 0x{depValue:X8}"
                            + (applied ? " - applied" : " - NO HOST, value not delivered"));
                    }
                    understood = true;
                    break;
                }

                case N5MicroFunction.StartProcess:      // 23B - MSG_START
                case N5MicroFunction.TrapContinue:      // 25B - shares MSG_START [V]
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
                        // the register block MEMORY-CONFIGURATION reports). Falling through to the
                        // 0x800 placeholder instead reads unrelated memory and hands the CPU a
                        // nonsense P (measured: 0x00210698).
                        uint ctxAreaBase = ContextBlockAreaBase;
                        if (ctxAreaBase == 0 && host.TryGetContextBlockAreaBase(out uint patchedBase))
                        {
                            ctxAreaBase = patchedBase;
                        }
                        if (ctxAreaBase == 0)
                        {
                            // KNOWN-WRONG PLACEHOLDER - see ContextBlockPlaceholderUses (plan item 5).
                            _contextBlockPlaceholderUses++;
                        }
                        LastStartContextAddress = ctxAreaBase != 0
                            ? ctxAreaBase + 0x100u + 0x100u * (uint)startX5Cpu
                            : 0x800u + 0x100u * ((uint)startX5Cpu + 1u);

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
                            // The 0x800 fallback below is the ORIGINAL PLACEHOLDER and is known
                            // to be wrong on a real machine: MEMORY-CONFIGURATION on a live
                            // SINTRAN III L reports the register block at ND-500 page 124B = 84,
                            // i.e. 0x2A000, not 0x800. Keeping it only so existing no-station
                            // flows behave exactly as before.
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
                        SetActiveProcessMessage(msgBase, "start-taken");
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
                    break;

                case N5MicroFunction.MonitorCallContinue: // 24B - MSG_CONMC (3MONCO)
                {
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
                    break;
                }

                case N5MicroFunction.WaitMonitorCall: // 26B - MSG_CONWR (3WMONCO)
                {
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
                    break;
                }

                case N5MicroFunction.Mono:
                    // 0o34 is a NAMESPACE COLLISION: the SYMBOL 3MONO=0o34 (ND500; semantics only
                    // partly documented) AND IMEMRD=0o34 in the B30 octobus copy family. On ND-5000
                    // the microcode dispatches 0o34 to the direction-fixed addrB->addrA block copy
                    // (proven byte-exact by the microword CpuND5000UC's IMEMWR-then-IMEMRD round-trip);
                    // on ND500 it stays the answer-only 3MONO. [differential-oracle finding 2026-07-21]
                    if (Generation != Nd500Generation.ND500)
                    {
                        // On B30 0o34 = IMEMRD, a READ (ND-500 side addrA -> buffer addrB).
                        PerformOctobusBlockCopy(msgBase, writeToNd500: false);
                    }
                    understood = true;
                    break;
                case N5MicroFunction.ReadPRegister:
                    // ── ANSWERS OK AND WRITES NOTHING (plan item 9.3). SINTRAN gets a success and
                    // reads whatever was already in the message. Carved 2026-09-28 so the fix is
                    // specified rather than guessed - and it is NOT the one-liner the item implies.
                    //
                    // The dispatch table sends 0o44 to 007721 (see the table note further down),
                    // and the routine is:
                    //     007721  ALU,ADIR A,P D,DP                        DP := P
                    //     007722  ALU,A-1 ... PASSAA AA,DP1 AB,IX          address arithmetic on DP1
                    //     007723  ALU,ADIR A,XD,DLADDR D,AM#20 JSR 007546
                    //     007724  ALU,AND A,AL#10 B,BM#0 SET COND,MZRO     test AL#10 bit 0
                    //     007725  C,ALU T,A-1 F,FONE A,AM#10 D,AM#20 JSR 007550
                    //     007726  ALU,ADIR A,AM#15 D,AM#20 JSR 007550
                    //     007727  JMP 011405                               -> message end
                    //
                    // So it writes THREE values through the message-write subs 007546/007550 - the
                    // same 007550 the fn-1 version answer uses - and P itself goes into DP and then
                    // through the address arithmetic at 007722, so what reaches the message may be a
                    // P-DERIVED ADDRESS rather than P. "Write P into a slot" would be another
                    // invented answer, just a more plausible one.
                    //
                    // WHAT IS OWED: carve 007546 and 007550 for which message halfword each write
                    // lands on (the MAR sequence decides it), then implement all three. Until then
                    // this stays an honest no-write rather than a guessed write - but it should not
                    // report success. Making it decline is a behaviour change on the env-gated boot
                    // lane and needs that lane to validate it.
                    understood = true;
                    break;
                default:
                    // Unknown micro-function -> error return. INFERRED: 5ERANSWER is
                    // "error return from ND-500" (SYMBOL); that an unknown MICFU
                    // produces it is a model choice, not carved.
                    //
                    // FAIL LOUDLY (Ronny 2026-07-27). Answering 5ERANSWER and moving on is how
                    // a real gap stays invisible: SINTRAN retries or degrades, the run limps
                    // along, and nobody finds out which micro-function we never implemented.
                    //
                    // ONLY THIS CASE THROWS, and the distinction is deliberate. Every other
                    // error answer in this switch is a message we DID understand and rejected
                    // on purpose - a generational MSG_ILLEG, a malformed parameter, a code the
                    // real hardware refuses. Those are modelled behaviour, not gaps. Reaching
                    // `default` means we do not know what the message IS, which is the only
                    // case that hides missing work.
                    if (StrictUnknownMessages)
                    {
                        throw new InvalidOperationException(
                            $"ND-500 mailbox: micro-function {micfu} (0o{System.Convert.ToString(micfu, 8)}) "
                            + $"at message 0x{msgBase:X6} is UNKNOWN (generation {Generation}). "
                            + "Answering 5ERANSWER would hide a real gap - carve the message and "
                            + "implement it. Set StrictUnknownMessages=false only in a test that is "
                            + "deliberately exercising the unknown-micro-function path.");
                    }
                    // Non-strict path (a test that deliberately allows unknowns): record a reason so
                    // the first-drop SCREAM below names it as an UNKNOWN message, not just a number.
                    NoteMessage("    UNKNOWN MICFU 0o" + System.Convert.ToString(micfu, 8)
                        + " - no servicer handler for this message - DECLINED (5ERANSWER)");
                    understood = false;
                    break;
            }

            LastProcessedMicroFunction = (N5MicroFunction)micfu;
            LastProcessedMessageAddress = msgBase;

            // LOG EVERY MESSAGE TO THE ND-500 (ND500_MSGLOG=1). One clear line per message: its
            // sequence, the MICFU + symbolic name, the message address, and whether we PROCESSED it
            // or dropped it with 5ERANSWER. This is the "log all messages to the 500 side"
            // instrument [Ronny 2026-09-12] - the ND-100 -> ND-500 message stream in full, on
            // demand. The DROP SCREAM below is always on, independent of this switch.
            _msgSeqForLog++;
            if (_msgLogAll)
            {
                host.ServicerLog($"[MSG->500] #{_msgSeqForLog} MICFU=0o{System.Convert.ToString(micfu, 8)}"
                    + $" ({MicfuName(micfu)}) msg@0x{msgBase:X6} => {(understood ? "processed" : "DROPPED (5ERANSWER)")}");
            }

            MessageProcessed?.Invoke(msgBase, micfu);

            // Answer status (high power-fail bits preserved, per NPL MP:992 idiom)
            // MORE PERMISSIVE THAN THE HARDWARE? SAY SO OUT LOUD.
            //
            // The ND500 MICFU dispatch table at 007636 (index = MICFU) routes three functions we
            // DO implement straight to the illegal catch-all at 007740 - verified word by word in
            // CONT-STORE-10611:
            //     007643  (0o5  3SWMESS)   JMP 7740
            //     007660  (0o22 STARTP0)   JMP 7740
            //     007665  (0o27 3FITRNSF)  JMP 7740
            // (The table self-confirms: 007702 = 0o44 3RPREG jumps to 007721, whose first word is
            // literally ALU,ADIR A,P D,DP - a read of the P register.)
            //
            // Real ND500 microcode answers 5ERANSWER to all three. We answer them. That is
            // harmless while SINTRAN never posts them on this lane - and the ND500 bring-up
            // starts the swapper through MON-60 007B LDSWA / 054B RUNSW, not through MICFU 0o22 -
            // but if one IS ever posted we would service something the hardware rejects, and that
            // fails QUIETLY, BY WORKING. A silent divergence hides a wrong path; a noisy one ends
            // it. So it is logged rather than "fixed": rejecting them outright would be a
            // behaviour change on a path nothing has been observed to take, which is how a
            // speculative fix becomes tomorrow's bug.
            if (Generation == Nd500Generation.ND500 && understood
                && (micfu == 0x05 || micfu == 0x12 /* 0o22 */ || micfu == 0x17 /* 0o27 */))
            {
                NoteMessage("    *** ND500 DIVERGENCE: MICFU 0o" + System.Convert.ToString(micfu, 8)
                    + " SERVICED, but the ND500 dispatch table routes it to the ILLEGAL catch-all"
                    + " (007740). Real hardware would answer 5ERANSWER here.");
            }

            // THE SAME DIVERGENCE EXISTS ON THE ND-5000 LANE, for a SMALLER set of codes.
            //
            // Carved 2026-08-30 from the RAW MICRO-5800-B30.DATA (16 bytes/word, ABS_ADDR =
            // bits 31..16), never a rendered listing. MSG_ILLEG is at 0o15221 and the MICFU
            // dispatch table is a consecutive run based at 0o15224 indexed by MICFU. The base is
            // calibrated on two labelled entries that land EXACTLY:
            //     arm 0o15246 -> 0o15660 = MSG_STARTP0   (index 0o22)
            //     arm 0o15247 -> 0o15671 = MSG_START     (index 0o23)
            // and confirmed a third time by an agreement nobody designed in: 0o25 3TRACO targets
            // 0o15671, the SAME handler as 0o23 3START, which the bus reference states
            // independently.
            //
            // On the B30:  0o5 3SWMESS -> 0o15221 MSG_ILLEG      ILLEGAL
            //              0o27 3FITRNSF -> 0o15221 MSG_ILLEG    ILLEGAL
            //              0o22 STARTP0 -> 0o15660 MSG_STARTP0   LEGAL  <-- differs from classic!
            //
            // THAT LAST LINE IS WHY THIS IS A SEPARATE CHECK AND NOT A WIDENED CONDITION. The
            // generations genuinely disagree about 0o22: the classic table sends it to the illegal
            // catch-all, the 5800 implements it. Folding the two lists together would flag a
            // legal 5800 function as a divergence - trading a silent wrong answer for a loud one.
            //
            // Honest status at the time of writing: no run has posted 0o5 or 0o27 to the CPU on
            // this lane (the MICFU histogram shows neither), so this is a LATENT gap rather than
            // an observed fault. It is logged rather than refused for the same reason the ND500
            // arm above is: refusing outright would be a behaviour change on a path nothing has
            // been observed to take, which is how a speculative fix becomes tomorrow's bug.
            if (Generation == Nd500Generation.ND5000 && understood
                && (micfu == 0x05 /* 0o5 3SWMESS */ || micfu == 0x17 /* 0o27 3FITRNSF */))
            {
                NoteMessage("    *** ND5000 DIVERGENCE: MICFU 0o" + System.Convert.ToString(micfu, 8)
                    + " SERVICED, but the ND-5800 B30 dispatch table routes it to MSG_ILLEG"
                    + " (0o15221). Real hardware would answer 5ERANSWER here.");
            }

            // A DECLINED MICFU IS NEVER A QUIET GAP - IT IS AN INFINITE RETRY. SAY SO.
            //
            // Twice in one night a single 5ERANSWER burned an entire run and announced itself
            // nowhere:
            //   MON 50B  ND500 DMEMRD unimplemented   132,042 identical requests, 12 MB monlog
            //   LINKER   zero-length DMEMRD refused     174,476 identical requests, 10m33s spin
            // Both looked like a hang, neither named its cause, and each cost hours. The reason
            // is structural rather than bad luck: the swapper has NOTHING ELSE TO DO but ask
            // again, so refusing a request it must complete converts a small gap into a livelock.
            //
            // What makes it invisible is that the MICFU tally alone cannot show it - 10B:174493
            // looks like a busy run. It took a SECOND number that ought to have agreed (17
            // DMEMRDs actually serviced) to expose it. This counter is that second number, made
            // permanent: consecutive declines of the SAME MICFU, reported once when they cross a
            // threshold no legitimate sequence reaches.
            //
            // Any accepted message resets the streak, so a few scattered declines - which are
            // normal, e.g. a generation-illegal MICFU probed once - never trip it.
            if (!understood)
            {
                if (micfu < _declineTotals.Length) _declineTotals[micfu]++;

                // SCREAM THE FIRST TIME EACH MICFU IS DROPPED - not only on a 64-in-a-row STORM
                // [Ronny 2026-09-12]. A message the ND-100 sends ONCE and we fail to process (a
                // segment-index setup write, the 412B-connect path, or any new one a DOM program
                // reaches) never hits the storm threshold, so it used to vanish into NoteMessage.
                // A single dropped message IS the B12/B24 signature - a message received but its
                // effect silently missing - so each DISTINCT dropped MICFU screams once here,
                // loudly, with its reason. The all-DOM-programs sweep asserts DroppedMessageMicfuCount == 0.
                if (micfu < _declineFirstReason.Length && _declineFirstReason[micfu] == null)
                {
                    _declineFirstReason[micfu] = string.IsNullOrEmpty(_lastDeclineReason)
                        ? "(no reason logged - the refusing arm is silent, itself worth fixing)"
                        : _lastDeclineReason;
                    DroppedMessageMicfuCount++;
                    // Console.Error so the SCREAM actually surfaces: host.ServicerLog routes to
                    // Logger.Log(Device), which a run may not capture (measured 2026-09-12 - it
                    // silently swallowed [FSCNT-ENTRY]/[FSCNT-REC]). A dropped-message scream that
                    // nobody sees is worthless, so it goes to a channel the harness always shows.
                    System.Console.Error.WriteLine(
                        "*** MESSAGE TO ND-500 DROPPED: MICFU 0o" + System.Convert.ToString(micfu, 8)
                        + " (" + MicfuName(micfu) + ") at msg 0x" + msgBase.ToString("X6")
                        + " answered 5ERANSWER - the ND-100 sent it and we did NOT process it. FIRST "
                        + "drop of this MICFU. If a program depends on it, its effect is silently "
                        + "missing (B12/B24 class: a mistranslated or dropped ND-100 -> ND-500 "
                        + "message). REASON: " + _declineFirstReason[micfu]);
                }

                if (micfu == _lastDeclinedMicfu)
                {
                    _consecutiveDeclines++;
                    if (_consecutiveDeclines == DeclineStormThreshold)
                    {
                        host.ServicerLog(
                            "*** DECLINE STORM: MICFU 0o" + System.Convert.ToString(micfu, 8)
                            + " (0x" + micfu.ToString("X2") + ") answered 5ERANSWER "
                            + DeclineStormThreshold + " times IN A ROW with nothing serviced in "
                            + "between. The requester cannot proceed and will retry forever - this "
                            + "is a LIVELOCK, not a slow run. Two multi-hour hunts this week had "
                            + "exactly this signature (MON 50B, and a zero-length DMEMRD)."
                            + (string.IsNullOrEmpty(_lastDeclineReason)
                                ? "  (no DECLINED reason was logged - the refusing arm is silent, "
                                  + "which is itself worth fixing)"
                                : "  REASON: " + _lastDeclineReason));
                    }
                }
                else
                {
                    _lastDeclinedMicfu = micfu;
                    _consecutiveDeclines = 1;
                }
            }
            else
            {
                // Progress: whatever was being refused, something moved.
                _consecutiveDeclines = 0;
                _lastDeclinedMicfu = -1;
            }

            ushort answer = (ushort)(understood ? N5MessageStatus.Answer : N5MessageStatus.ErrorAnswer);

            // WHAT WE ANSWER, mirroring MessageLog (2026-08-24).
            //
            // place-domain prints "NOT KNOWN TRAP at program address: 5 400B" while our CPU
            // posts NO trap at all (TRAPS posted=0), so the trap number ND-500-MON renders must
            // come out of the ANSWER MESSAGE - either a field we set wrongly or one we leave
            // untouched that the microcode rewrites.
            //
            // Deliberately the same fields the microword load log prints on its EV ANSWER lines
            // (N5STA, MICFU, STOPR, NUMPA, MCNO, TRAPN) so the two lanes diff line for line, the
            // technique that found the 3DEPR defect. Reference answer for a PHYSWR, measured:
            //   EV ANSWER msgByte=00000E30 N5STA=0003 MICFU=0019 STOPR=0021 NUMPA=2800
            //             MCNO=0002 TRAPN=0000
            {
                ushort aMicfu = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.MICFU * 2));
                ushort aStopr = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.STOPR * 2));
                ushort aNumpa = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.NUMPA * 2));
                ushort aMcno = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.MCNO * 2));
                ushort aTrapn = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.TRAPN * 2));
                NoteMessage(
                    $"  ANSWER N5STA={answer:X4} MICFU={aMicfu:X4} STOPR={aStopr:X4} "
                    + $"NUMPA={aNumpa:X4} MCNO={aMcno:X4} TRAPN={aTrapn:X4} "
                    + (understood ? "(understood)" : "(5ERANSWER)"));
            }

            uint headerBase = host.MailboxHeaderBase;
            if (headerBase == 0)
            {
                // ND-500: no shared-memory header - plain answer write, completion
                // via the activate/finish protocol in the host.
                host.WriteNd100Word(staAddr, (ushort)(staHighBits | answer));
            }
            else
            {
                // Samson/octobus GIVEINT tail [V 025422-025441, architecture §7.2]:
                // under X5SEM - write N5STA, insert the answered message's address
                // into the X5FIF ring at X5FYL, advance X5FYL mod X5MXF - then the
                // host sends the interrupt frame (AnswerWritten). LOCK_QUE is a
                // test-and-set spin in the microcode; the emulator bounds it and
                // proceeds unlocked with a log rather than hanging (emulator guard).
                bool taken = false;
                for (int attempt = 0; attempt < 10000; attempt++)
                {
                    if (host.TryTakeSemaphore(headerBase))
                    {
                        taken = true;
                        break;
                    }
                }
#if DEBUG_DETAIL
                if (!taken)
                    host.ServicerLog($"MAILBOX answer @word 0x{msgBase >> 1:X6}: X5SEM never freed - answering UNLOCKED (emulator guard)");
#endif
                host.WriteNd100Word(staAddr, (ushort)(staHighBits | answer));
                AnswerRingInsert(headerBase, msgBase);
                if (taken)
                    host.ReleaseSemaphore(headerBase);
            }

            // Host-specific answer signalling (ND500: no-op, completion via the
            // return value; octobus: interrupt frame - see IServicerHost.AnswerWritten).
            host.AnswerWritten(msgBase);

#if DEBUG_DETAIL
            // Decoded ANSWER trace: what we sent back
            host.ServicerLog($"MAILBOX ANSW @word 0x{msgBase >> 1:X6}: N5STA={(understood ? "ANSWER(3)" : "5ERANSWER(4)")}" +
                (staHighBits != 0 ? $"+pf(0x{staHighBits:X4})" : "") +
                $" for MICFU={MicfuName(micfu)} - {DecodeMailboxMessage(msgBase)}");
#endif
            return true;
        }

        /// <summary>
        /// Answer the running process's OWN activation message with a MON-call
        /// stop record - the microcode's CALL_MON -> CALL_END -> MSG_END0 path
        /// made explicit (pseudocode §3.8, offsets byte-verified in §3.10):
        ///   saved P (= L, the microcode does P := L before stopping) -> the
        ///   32-bit N500A slot at HW 7-8; STOPR@11B := 1 (MOCALL);
        ///   NUMPA@12B := argc; MCNO@13B := MON number;
        ///   parameter ADDRESSES as 32-bit values at HW 0o40+2k and parameter
        ///   VALUES as 32-bit values at HW 0o100+2k (TWO STRIDED ARRAYS [V] -
        ///   not (addr,value) pairs; argc ≤ 16 = the slot limit);
        ///   then N5STA := 3 (ANSWER) with power-fail bits preserved, the
        ///   Samson ring insert when applicable, and AnswerWritten so the host
        ///   raises its interrupt (ND500 must fire completion HERE - the stop
        ///   happens outside the synchronous activate).
        /// Runs on the CPU's thread (called from the MON sink).
        /// </summary>
        /// <returns>false when no process message is active (nothing written).</returns>
        public bool AnswerMonitorCallStop(uint savedP, ushort monNumber, uint argCount, uint[] argAddresses, uint[] argValues)
        {
            lock (_engineLock) // serialize vs a concurrent ND500 IOX-thread activate (R2)
            {
                return AnswerMonitorCallStopLocked(savedP, monNumber, argCount, argAddresses, argValues, answerInPlace: true);
            }
        }

        /// <summary>
        /// The C# stand-in for CALL_MON..CALL_MON9 ONLY: writes the MOCALL stop record (N500A,
        /// STOPR=1, NUMPA, MCNO, the argument address array at 0o40 and the value array at 0o100,
        /// plus the inline user buffer for the 504B/511B/512B family) into the running process's
        /// message and returns. It does NOT write N5STA := ANSWER, does not touch the answer ring,
        /// the semaphore or the doorbell, and does not clear the active message: the microword CPU
        /// continues in the real microcode at LOCK_QUE -> CALL_END9 -> MSG_END0 -> GIVEINT ->
        /// CNTXTSAVE -> IDLE and does all of that itself (<c>CpuND5000UC.NativeMonitorCallExit</c>,
        /// ND5000UC rung 10, 2026-09-09). Its 3MONCO restart is then claimed by IDLE and run by
        /// MSG_CONMC, which is why the address array must be in the message - that is the
        /// microcode's private note of where each returned value goes (reference §5.3).
        /// </summary>
        /// <returns>false when no process message could be resolved (nothing written).</returns>
        public bool WriteMonitorCallStopRecord(uint savedP, ushort monNumber, uint argCount, uint[] argAddresses, uint[] argValues)
        {
            lock (_engineLock)
            {
                return AnswerMonitorCallStopLocked(savedP, monNumber, argCount, argAddresses, argValues, answerInPlace: false);
            }
        }

        /// <summary>
        /// DIAGNOSTIC: render the operand ADDRESSES a monitor-call answer was handed.
        /// </summary>
        /// <param name="argCount">Number of arguments the call carries.</param>
        /// <param name="argAddresses">The operand addresses, or null when none were supplied.</param>
        /// <returns>A fragment such as <c> addr[0]=080240B0 1=080240B4 2=00000000</c>.</returns>
        /// <remarks>
        /// An address of 0 means "this slot carries no operand". Printing it beside the value is
        /// the only way to tell a real zero from an absent one - section 247.
        /// </remarks>
        private static string BuildArgAddrTrace(uint argCount, uint[] argAddresses)
        {
            if (argAddresses == null)
                return "  addr=NULL(no addresses supplied)";
            var sb = new System.Text.StringBuilder("  addr");
            for (uint k = 0; k < argCount && k < 8; k++)
            {
                sb.Append(k == 0 ? "[0]=" : $" {k}=");
                sb.Append(k < argAddresses.Length ? $"{argAddresses[k]:X8}" : "----short----");
            }
            return sb.ToString();
        }

        /// <summary>
        /// DIAGNOSTIC: render the argument VALUES a monitor-call answer is about to write.
        /// </summary>
        /// <param name="argCount">Number of arguments the call carries.</param>
        /// <param name="argValues">The values, or null when the caller supplied none.</param>
        /// <returns>
        /// A short trace fragment such as <c> argv[0]=00000001 1=00000000</c>, or a fragment
        /// naming the null case.
        /// </returns>
        /// <remarks>
        /// A missing array and an array of zeros produce the same bytes in the message but mean
        /// different things - one is "the caller passed nothing", the other is "the caller passed
        /// zero". Sections 245 and 246 turn on exactly that distinction, so they render
        /// differently here.
        /// </remarks>
        private static string BuildArgValueTrace(uint argCount, uint[] argValues)
        {
            if (argValues == null)
                return "  argv=NULL(no values supplied)";
            var sb = new System.Text.StringBuilder("  argv");
            for (uint k = 0; k < argCount && k < 8; k++)
            {
                sb.Append(k == 0 ? "[0]=" : $" {k}=");
                sb.Append(k < argValues.Length ? $"{argValues[k]:X8}" : "----short----");
            }
            return sb.ToString();
        }

        private bool AnswerMonitorCallStopLocked(uint savedP, ushort monNumber, uint argCount, uint[] argAddresses, uint[] argValues, bool answerInPlace)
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

            // ANSWER ON THE RUNNING PROCESS'S OWN MESSAGE.
            //
            // ActiveProcessMessageAddress is a SINGLE global meaning "the message to answer on",
            // set by whoever started or restarted a process LAST and cleared on every answer. From
            // PLACE-DOMAIN onward TWO processes are live, so when the swapper stops while CPU-STAT
            // was restarted last, the swapper's private MON 377B (N5SWAP) is written into
            // CPU-STAT's message - and SINTRAN rightly answers 1013B "illegal monitor call
            // number", because a non-swapper process may not make the swapper's call.
            //
            // MEASURED 2026-08-25, two independent lanes, no exceptions:
            //   377B on the swapper's own message 0x420D30 - 78 calls, ALL K=0
            //   377B on CPU-STAT's message        0x420E30 - 46 calls, ALL K=1 FUNCV=0x20B
            // both from the SAME caller (ret=0x08008255, swapper code). Same code, two messages,
            // opposite answers - so the MESSAGE decides the outcome, not the request.
            //
            // The hardware has no such pointer: it answers the process's OWN activation message in
            // place, one per process (MESSBUFF), the current message being part of the process
            // context. The single global is the emulation's invention and is the defect. Prefer the
            // loaded process's message; keep the global only when process identity is genuinely
            // unknown, so an unrecorded process degrades to exactly the previous behaviour.
            //
            // This special-cases NOTHING - not 377B, not the swapper, not CPU-STAT. Every process
            // is answered on its own message. The selection itself lives in one place so the trap
            // answer below cannot drift away from it.
            uint msgBase = ResolveMessageForRunningProcess("mon-stop");
            if (msgBase == 0)
                return false;

            // WHAT DOES THE MICROCODE OWE THIS MON? (see Nd500MonMicrocodeRole.cs)
            //
            // Answered from a carved table, not from an `if` here, and the FIRST sighting of each
            // MON number is logged with its evidence grade. That log line is the whole point: three
            // things we act on are currently only believed, and until now a run could not tell us
            // whether it had touched any of them -
            //   511B/512B's inline layout is INFERRED, so the first program to use one tests it;
            //   513B is excluded ON PURPOSE, so a 513B-heavy program misbehaving has a known
            //     first place to look instead of a re-argument about adjacency;
            //   the assist families (500B/501B/502B/600B, 270B/271B/333B/335B, 201B) were measured
            //     to have ZERO users across all ten vendor programs - ONE sighting refutes that.
            //
            // Everything not in the table is Forwarded, which is the default, the common case and
            // the project's actual goal. This classification NEVER answers a MON call.
            Nd500MonMicrocodeRole monRole = MonRoles.Observe(monNumber, Generation, host);

            if (argCount > 16)
                argCount = 16; // the microcode's slot limit [V CALL_MON argc check]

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

            if (!answerInPlace)
            {
                // The record is written; the microcode finishes the stop (N5STA, ring, doorbell,
                // CNTXTSAVE) itself - see WriteMonitorCallStopRecord. The active-message pointer is
                // left alone for the same reason: the microcode's own srf[ADR_MESS] is the truth and
                // the next stop re-derives it from there.
                MonitorCallStopsLeftToMicrocode++;
                return true;
            }

            AnswerActiveProcessMessage(msgBase);
#if DEBUG_DETAIL
            host.ServicerLog($"MAILBOX MON-STOP @word 0x{msgBase >> 1:X6}: MOCALL MCNO={System.Convert.ToString(monNumber, 8)}B " +
                $"NUMPA={argCount} savedP=0x{savedP:X8} SWPFU={LastAnswerSwpfu} - answered in place");
#endif
            return true;
        }

        /// <summary>
        /// FUNCTIONAL SWAPPER (D4, 2026-07-19): synthesize the swapper's MON 377B (N5SWAP)
        /// self-announce on its OWN activation message, exactly as the swapper microcode would
        /// if it ran. On this ND-5800 image the swapper is 128-bit control-store MICROCODE with
        /// NO macro-code image (VERIFIED: the 14B swapper image SINTRAN places is page tables +
        /// zero data - see ND500-D4-RUN-BLOCKER-FINDING sec 12c), so the functional CpuND500
        /// cannot execute it. Instead we emulate its aliveness signal directly: MON 377B with
        /// first arg VALUE=1, STOPR:=MOCALL(1), N5STA:=ANSWER(3), doorbell. SINTRAN's SWPDECODER
        /// turns this into SWMSG.N5STA := PSWWAIT(7) = "swapper free" (catalog 7d), so
        /// "> Loading Swapper" stops recurring and placement proceeds. savedP is the swapper
        /// entry (diagnostic; SINTRAN does not read it at stop time - carver R2). MON 377B octal
        /// = 0x00FF; argc 4 per the swapper-k01-pseg carve (7d step 3).
        /// <para><b>IT HAS NO CALLERS (checked 2026-09-28, plan item 9.5).</b> A sweep of every .cs
        /// file in the solution finds only this declaration and one mention inside another comment.
        /// So the fabricated MON 377B - invented argument array <c>{1,0,0,0}</c>, null argument
        /// addresses - is a LATENT fabrication, not a live one, and the island plan was wrong to
        /// imply it is currently answering for the swapper.</para>
        /// <para><b>If it is ever wired up, it must not be on the ND-500 microword lane.</b> The
        /// justification above is specific to the ND-5800 image, where the swapper is 128-bit
        /// control-store microcode with no macro image for the functional CPU to execute. On the
        /// microword lane the engine RUNS the real swapper - fn 3 and fn 5 to completion - so
        /// synthesising its aliveness signal there would either double-announce or mask a real
        /// failure to reach that point, which is the worse of the two.</para>
        /// <para>Kept rather than deleted (repo rule), but marked: an uncalled public method that
        /// fabricates a monitor call is exactly the thing someone wires up later because it looks
        /// like it was meant to be used.</para>
        /// </summary>
        public void AnnounceSwapperAlive(uint msgBase, uint savedP)
        {
            lock (_engineLock)
            {
                SetActiveProcessMessage(msgBase, "announce-swapper-alive");
                AnswerMonitorCallStopLocked(savedP, 0x00FF, 4, null, new uint[] { 1u, 0u, 0u, 0u }, answerInPlace: true);
            }
        }

        /// <summary>
        /// The shared 24B/26B restart-record fetch [V MSG_CONMC 015676-751, and
        /// MSG_CONWR joins the same flow @015703]: KFLIP @ HW 0o11, FUNCV 32-bit
        /// @ HW 0o13-0o14, NUMPA re-used as the write-back MASK - per set bit k
        /// the 32-bit address @0o40+2k pairs with the 32-bit value @0o100+2k
        /// (carver R6 / MSG_CONMC_33 loop). Returns mask-filtered parallel
        /// arrays (rare path - one restart per MON call).
        /// </summary>
        // The 26B message being taken right now, or 0. Set only around the host's
        // OnWaitMonitorCallRestart; a trap stop raised inside it is answered on this message and
        // sets _takeTrapped.
        private uint _takeMessageInProgress;
        private bool _takeTrapped;

        /// <summary>
        /// 26B restarts whose answer copy trapped (a missing page) and were answered as a trap
        /// stop on the 26B message instead of being taken. SINTRAN resends each one after the
        /// page-in.
        /// </summary>
        public int WaitMonitorCallTakesTrapped { get; private set; }

        private void ReadRestartRecord(uint msgBase, out uint funcv, out bool kFlag,
            out uint[] wbAddrs, out uint[] wbVals)
        {
            ushort kflip = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.STOPR * 2));
            funcv = ((uint)host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.MCNO * 2)) << 16)
                  | host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.MSWMC * 2));
            kFlag = kflip != 0;
            ushort mask = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.NUMPA * 2));

            int pairCount = 0;
            for (int k = 0; k < 16; k++)
                if ((mask & (1 << k)) != 0)
                    pairCount++;
            wbAddrs = new uint[pairCount];
            wbVals = new uint[pairCount];
            int p = 0;
            for (uint k = 0; k < 16; k++)
            {
                if ((mask & (1u << (int)k)) == 0)
                    continue;
                uint addrSlot = msgBase + (0x40u + 4u * k); // HW 0o40+2k
                uint valSlot = msgBase + (0x80u + 4u * k);  // HW 0o100+2k
                wbAddrs[p] = ((uint)host.ReadNd100Word(addrSlot) << 16) | host.ReadNd100Word(addrSlot + 2);
                wbVals[p] = ((uint)host.ReadNd100Word(valSlot) << 16) | host.ReadNd100Word(valSlot + 2);
                p++;
            }
        }

        /// <summary>
        /// The shared taken-restart tail: writes MICFU := 23B, then the message becomes the
        /// process's new answer-in-place target (WAITING until the next stop).
        /// </summary>
        /// <remarks>
        /// *** CORRECTION 2026-11-03: ON THE ND-5000 (MICRO-5800-B30) THE WRITE IS REAL. ***
        /// The refutation below read a store of 8192 words with ND-500 field names (EA1, AM#20,
        /// MEM,RD1) - that is the ND-500 CONT-STORE-10611 (8192 x 18 bytes), not the ND-5000
        /// store, which is 16384 words of 16 bytes. In MICRO-5800-B30.DATA (MICRO-5800-B30.LABE:
        /// MSG_CON10 = 015715) the raw words are:
        ///
        ///   015715: 50 00 00 00 00 01 80 00 00 00 01 08 1b ce a2 0c   address message byte 0x0C
        ///   015716: 50 00 00 09 d3 71 80 00 00 00 00 02 1b cf 00 13   write the constant 0x0013
        ///
        /// Byte 0x0C is HW 6 = MICFU, and 0x0013 is 23B. The two-step shape is the same as the
        /// documented monitor-call stop writes: 004010 ends "a2 16" and 004011 writes MCNO at
        /// byte 0x16 (ND5000UC docs/ND5000-DOM-LOAD-MONCALL-MICROCODE-REFERENCE-2026-08-20.md
        /// §3.2, which also reads 015716 as WR,POF MARG=023 at ORCON 0x0C). MSG_CON10 runs after
        /// the 26B copy and just before EXECUTE, so a 26B whose copy TRAPPED never gets 23B -
        /// the servicer skips this tail then (see the 26B case and AnswerTrapStopLocked).
        /// MEASURED in nd500x/nd100x on 2026-11-03: SINTRAN resends a trapped 26B only when MICFU
        /// is still 26B (SWPDECODER, MP-P2-N500.NPL near 135641).
        ///
        /// What still holds below: the ND-500 store was searched and no 23B write was found
        /// there. This method writes 23B on both generations; whether the ND-500 should is open.
        ///
        /// *** THE "[V 015715]" CITATION THIS CARRIED IS FALSE. REFUTED 2026-08-25 BY READING
        ///     THE IMAGE. *** It claimed the microcode's "MSG_CON10 MICFU := 23B bookkeeping",
        /// graded [V] = read out of the real store. It is not there:
        ///
        ///   015714/ ALU,ADIR A,DATA D,AM#20 MEM,RD1 MEMNBY=3 NEXT W,PMEM AA+AB AB,DPARG AA,EA1 4
        ///   015715/ ALU,ADIR A,DATA COND,MSGN NEXT SET W,PMEM
        ///
        /// 015715 is a conditional READ of DATA (preceded by a MEM,RD1 at EA1+4), not a store of
        /// anything, and it does not name a message field. Nor is the write anywhere else: across
        /// all 8192 words exactly TWO load the constant 23B - 010214 and 010225 - and both put it
        /// in AM#33 and jump to 010312, which is the CACHE routine (ICLCACH/DCLCACH, IZPA->ISCFA,
        /// DZPA->DSCFA). NO MICROWORD WRITES 23B TO A MESSAGE MICFU FIELD.
        ///
        /// Corroborating negative from the stop path: the monitor-call stop builder 010527-010543
        /// writes P, STOPR:=1, NUMPA and MCNO, clears S1 bit 2, does ICCLR and sets AM#37:=-1 -
        /// and never touches offset 6. So "answer-in-place leaves MICFU UNTOUCHED" is confirmed
        /// directly from the microcode, which makes this write OURS and not the hardware's.
        ///
        /// BEHAVIOUR DELIBERATELY LEFT ALONE. A false citation is not by itself evidence the write
        /// is harmful, and changing engine behaviour on that basis is exactly the mistake made
        /// earlier today with the page-fault subtype (a guess shipped on a plausible story, then
        /// retracted). What IS measured on the LED-FORTRAN-A01 stall: SWMSG carries MICFU=0x0013
        /// (this write) and the domain message carries 0x0008, while BOTH readers that matter
        /// (135601/135604 via CSWPM, 145035 via MSGTOSW) compare against 3SWMESS=5 - so neither
        /// test currently mis-fires because of it. Remove or keep it on MEASUREMENT, not on this
        /// comment. [D]
        /// </remarks>
        private void TakeRestartTail(uint msgBase, ushort micfu)
        {
            host.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.MICFU * 2), 0x13 /* 23B */);
            SetActiveProcessMessage(msgBase, "restart-tail");
            LastProcessedMicroFunction = (N5MicroFunction)micfu;
            LastProcessedMessageAddress = msgBase;
        }

        /// <summary>
        /// T1: answer the running process's activation message with a TRAP stop
        /// record - the microcode's TRAP_GENx -> MSG_END path (pseudocode §3.9,
        /// offset table §3.10):
        ///   STOPR@11B := 2 (TRAPCODE) [V 013513/013571];
        ///   TRAPN@16B := trap number (page fault = 46B) [V TRAP_GEN1C/4C];
        ///   saved P into the status-word slots HW 0o12 and 0o14 (the
        ///   TRAP_GEN4B shape [V 013572/013573] - trap stops do NOT write P at
        ///   HW 7; the NUMPA/FUNCV area is unused for STOPR=2). The 32-bit
        ///   write WIDTH at those slots is [D] - the listing shows two writes,
        ///   halfword-vs-word not pinned;
        ///   fault parameters at HW 0o17-0o30, layout CARVED per trap number
        ///   (CARVE-ANSWER-TRAP-RECORD-OFFSETS-AND-MMS-BITS-2026-08-11, B30
        ///   ADACT/ORCON pipeline decode; ND500 layout INFERRED identical via
        ///   the shared message contract):
        ///     page fault 46B (TRAP_GEN4): fault LA @ 0o17-0o20, physical
        ///       segment @ 0o21, MMS status @ 0o22-0o23;
        ///     all other stop traps (TRAP_GEN3+3B/3C): fault LA @ 0o17-0o20,
        ///       MMS status @ 0o21-0o22, phys addr @ 0o23-0o24, phys seg @
        ///       0o25, WR register @ 0o26, ASTS @ 0o27, BADAP @ 0o30.
        ///   MMS status word (hardware order, ND-05.017.01 A.12): read-vs-write
        ///   is STATE7-5 = bits 31-29 (100=read, 101=write), bit 6 = 0 DATA /
        ///   1 PROGRAM, bit 11 = TSB miss, bits 3-0 = trap sub-code.
        ///   SINTRAN's consumer side (PROGS STOPR dispatch @146726, builder
        ///   @064300) MOVEWs HW 0o12..0o41 verbatim into the user's 200B
        ///   trap-info block, and RUNN's stop reason 5DD1 = (0, TRAPN) -
        ///   CARVE-ANSWER-PRSTART-STOPINFO-SOURCE-2026-08-11.
        /// Then the shared stop-answer tail (N5STA := 3, power-fail preserved,
        /// Samson ring, AnswerWritten). The microcode's "N5STA := 4 if no
        /// process was running" case does not arise here: with no active
        /// process message this returns false and the CPU keeps its legacy
        /// halt path (there is no message to answer).
        /// Runs on the CPU's thread (called from the trap sink).
        /// </summary>
        /// <returns>false when no process message is active (nothing written).</returns>
        public bool AnswerTrapStop(ushort trapNumber, uint trappingPc, uint trapAddress)
        {
            // The ITrapSink seam carries only (trap, P, LA); the extra record
            // fields go in as 0 = "not collected" until the MMU fault path is
            // plumbed through (see the carve doc for what each slot needs).
            return AnswerTrapStop(trapNumber, trappingPc, trapAddress, mmsStatus: 0, physicalSegment: 0);
        }

        /// <summary>
        /// Full-record variant: callers that know the MMS status word and the
        /// failing physical segment (DMM,CAP low 13 bits) supply them here and
        /// they land in the carved per-trap slots. 0 = slot written as 0.
        /// </summary>
        public bool AnswerTrapStop(ushort trapNumber, uint trappingPc, uint trapAddress, uint mmsStatus, ushort physicalSegment)
        {
            lock (_engineLock) // serialize vs a concurrent ND500 IOX-thread activate (R2)
            {
                return AnswerTrapStopLocked(trapNumber, trappingPc, trapAddress, mmsStatus, physicalSegment);
            }
        }

        /// <summary>
        /// A DMEMRD (10B) or DMEMWR (11B) whose bytes did not all translate: when the host's
        /// walk finds a page fault, write it into the message for SINTRAN and the swapper.
        /// Port of nd500x fb39715 (ndbus_servicer.c note_dmem_page_fault).
        /// </summary>
        /// <remarks>
        /// WHAT SINTRAN DOES WITH IT (MP-P2-N500.NPL): DECOERRMESS 135240-135273 reads TRAPN and
        /// MICFU of an error answer; 46B with 3RMED or 3WMED goes to ITRAPDECODER, which writes
        /// MSWPFAULT into TRAPN and starts the swapper with the message's address
        /// (135336-135367). After the swapper's OK answer SWPDECODER marks the same message
        /// MSGN500 again and activates it (135654-135670): the transfer is made again from the
        /// same fields.
        ///
        /// WHICH WORDS ARE WRITTEN: TRAPN (16B) := 46B and the page-fault part of the trap
        /// record - fault logical address (17B-20B), physical segment (21B) and the status -
        /// in the layout <see cref="AnswerTrapStopLocked"/> writes for a process stopped on 46B
        /// for this generation (ND-5000: MMS status 22B-23B; ND500: one composed status
        /// halfword in 22B, CS 011314-011316). STOPR (11B) and the two saved P's (12B-15B) of
        /// that record are NOT written: in a DMEMRD/DMEMWR those words are N100A, NRBYT and
        /// 5DITN, SINTRAN sends the message again without setting them again (SWPDECODER sets
        /// them again only for 3WMONCO, 135641-135652), and no process stopped here, so there
        /// is no P to report. That choice is read from SINTRAN's code, not from a manual:
        /// ND-05.012.01 section 13.5/13.6 lists the fields of the two transfers and says nothing
        /// about a fault in them.
        ///
        /// Before this, the transfer was declined with TRAPN untouched: TRAPN kept an older
        /// stop's 46B, the swapper was asked for a page already in memory, and COBOL-85 K01's
        /// first MON 162B was read again for ever (nd-lang BUGS.md P15).
        ///
        /// The process the message names stays stopped where it was (on its monitor call), so
        /// nothing about its stop kind changes, and the message is not the process's
        /// answer-in-place message, so no per-process state is touched.
        /// </remarks>
        /// <returns>True when the record was written (the caller answers 5ERANSWER).</returns>
        private bool NoteDmemPageFault(uint msgBase, string kind, uint logical, int count, bool isWrite)
        {
            if (ProcessHost == null
                || !ProcessHost.TryFindDataFault(logical, count, isWrite, out Nd500DataFault fault))
            {
                return false;
            }

            host.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.TRAPN * 2), 0x26);   // 46B page fault
            host.WriteNd100Word(msgBase + 0x0F * 2, (ushort)(fault.LogicalAddress >> 16));
            host.WriteNd100Word(msgBase + 0x10 * 2, (ushort)(fault.LogicalAddress & 0xFFFF));
            if (Generation == Nd500Generation.ND500)
            {
                // ND500 46B record (CS 011314-011316), as AnswerTrapStopLocked writes it:
                // segment with the 12-bit mask 7777B in 21B, ONE status halfword in 22B =
                // subtype | program-side bit (bit 6) | write bit (bit 9); 23B is NOT written.
                uint where = fault.MmsStatus & 0x0Fu;
                uint sideBit = fault.MmsStatus & 0x40u;
                ushort writeBit = IsWriteAccessClass(fault.MmsStatus) ? (ushort)0x0200 : (ushort)0;
                host.WriteNd100Word(msgBase + 0x11 * 2, (ushort)(fault.PhysicalSegment & 0x0FFF));
                host.WriteNd100Word(msgBase + 0x12 * 2, (ushort)(Nd500PageFaultSubtype(where) | sideBit | writeBit));
            }
            else
            {
                // B30 ND-5000 46B record (TRAP_GEN4 layout): physical segment 21B, MMS status 22B-23B.
                host.WriteNd100Word(msgBase + 0x11 * 2, fault.PhysicalSegment);
                host.WriteNd100Word(msgBase + 0x12 * 2, (ushort)(fault.MmsStatus >> 16));
                host.WriteNd100Word(msgBase + 0x13 * 2, (ushort)(fault.MmsStatus & 0xFFFF));
            }
            DmemPageFaults++;

            NoteMessage($"    {kind} page fault: N500A=0x{logical:X8} NRBYT={count} - fault at "
                + $"0x{fault.LogicalAddress:X8} psn={fault.PhysicalSegment} mms=0x{fault.MmsStatus:X8}, "
                + "answered 5ERANSWER with TRAPN 46B");
            return true;
        }

        /// <summary>
        /// The ND500 page-fault subtype for this emulator's MMWHERE nibble (the low byte of the
        /// 22B status halfword of the ND500 46B record). Used by the trap-stop record and by the
        /// DMEMRD/DMEMWR page-fault record; the reasoning is in AnswerTrapStopLocked's ND500 arm.
        /// </summary>
        private static ushort Nd500PageFaultSubtype(uint where)
        {
            ushort subtype;
            if (where == 0xD) subtype = 6;                  // zero PST entry
            else if (where == 0xE) subtype = 7;             // zero 1st-level PTE
            else if (where == 0xF) subtype = 8;             // zero 2nd-level PTE (10B)
            else subtype = (ushort)where;                   // unknown: pass it through rather
                                                            // than invent a code, so a bad
                                                            // value stays visible as itself
            // EXPERIMENT 2026-09-23 (B4, LINKER-B01): ND500_PF_SUBTYPE_F=<n> posts <n> instead
            // of 10B for the zero-2nd-level-PTE kind. The swapper's fault worker has a
            // zero-fill arm for "uninitialized file" segments (descriptor byte 5 bit 0x08,
            // request type 0o60, page bitmap bit clear -> 1000022727 set1 r.20) that a
            // plain read of a hole never reached; the subtype is what selects the request
            // type, and the 10B here is the one value of the three that was never carved.
            {
                string ov = Environment.GetEnvironmentVariable("ND500_PF_SUBTYPE_F");
                if (where == 0xF && !string.IsNullOrEmpty(ov) && ushort.TryParse(ov, out ushort ovSub))
                    subtype = ovSub;
            }
            return subtype;
        }

        /// <summary>
        /// True when the MMS status word's access class (bits 31-29) is a write class (1, 2, 5,
        /// 7) - see the THE WRITE BIT note in AnswerTrapStopLocked's ND500 arm.
        /// </summary>
        private static bool IsWriteAccessClass(uint mmsStatus)
        {
            uint accessClass = (mmsStatus >> 29) & 7u;
            return accessClass == 1 || accessClass == 2 || accessClass == 5 || accessClass == 7;
        }

        private bool AnswerTrapStopLocked(ushort trapNumber, uint trappingPc, uint trapAddress, uint mmsStatus, ushort physicalSegment)
        {
            // Counted BEFORE anything can refuse, so the decline below is never silent.
            TrapStopsAttempted++;

            // ANSWER ON THE FAULTING PROCESS'S OWN MESSAGE - same invariant as the monitor-call
            // answer above, and for two reasons that used to be treated as one:
            //
            //  * CLEARED pointer. ActiveProcessMessageAddress is cleared as soon as ANY message is
            //    answered, so a process that faults twice in a row - answered once, restarted,
            //    faults again - found it 0 and the second post was REFUSED. MEASURED on CPU-STAT:
            //    two faults at one PC one byte apart, took=True then took=False, and the refusal
            //    crashed the CPU because PGF is classified Fatal.
            //
            //  * WRONG pointer. With two processes live it can be non-zero and name the OTHER
            //    process - the defect behind the 46 rejected MON 377B calls. A "fall back only
            //    when it is 0" test cannot catch that case, because it never is 0.
            //
            // The microcode has no such ambiguity: it answers the process's OWN activation message
            // in place, one per process (MESSBUFF). So take the loaded process's message FIRST and
            // treat the global as the last resort, not the default.
            uint msgBase;
            if (_takeMessageInProgress != 0)
            {
                // A fault raised WHILE a 26B is being taken (its answer copy hit a missing page):
                // the microcode's current message is that 26B message (ADR_MESS at 015705), so the
                // trap stop goes there, not to the process's start message.
                msgBase = _takeMessageInProgress;
                _takeTrapped = true;
            }
            else
            {
                msgBase = ResolveMessageForRunningProcess("trap-stop");
            }

            if (msgBase == 0)
            {
                // DECLINED - and that is invisible from outside, which matters here: the CPU
                // posts trap 46B (page fault) at the domain's entry and SINTRAN is told the
                // process stopped for no reason (STOPR=0000 TRAPN=0000), so the swapper has no
                // fault address to page in and SINTRAN reports "The Swapper stopped".
                NoteMessage(
                    $"  TRAP-STOP DECLINED trap={System.Convert.ToString(trapNumber, 8)}B "
                    + $"pc=0x{trappingPc:X8} addr=0x{trapAddress:X8} - no ActiveProcessMessageAddress"
                    + $" [seq={++_trapStopSeq}]");
                return false;
            }

            // WHICH MESSAGE the trap is answered on. ActiveProcessMessageAddress is a SINGLE
            // field set by whichever start was taken last, and from PLACE-DOMAIN onward there
            // are TWO live processes - the swapper at msgByte 0x0D30 and the domain at 0x0E30.
            // Answering a domain trap on the swapper's message (or vice versa) is the same
            // "last one wins" shape that made 3WREG apply the wrong register image.
            NoteMessage(
                $"  TRAP-STOP trap={System.Convert.ToString(trapNumber, 8)}B "
                + $"pc=0x{trappingPc:X8} addr=0x{trapAddress:X8} -> msgByte=0x{msgBase:X8}"
                + $" [seq={++_trapStopSeq}]");

            host.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.STOPR * 2), 2); // TRAPCODE

            // Saved P -> HW 0o12-0o13 and again HW 0o14-0o15 (TRAP_GEN4B [V], width [D])
            host.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.NUMPA * 2), (ushort)(trappingPc >> 16));
            host.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.MCNO * 2), (ushort)(trappingPc & 0xFFFF));
            host.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.MSWMC * 2), (ushort)(trappingPc >> 16));
            host.WriteNd100Word(msgBase + (uint)((N5MessageOffsets.MSWMC + 1) * 2), (ushort)(trappingPc & 0xFFFF));

            host.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.TRAPN * 2), trapNumber);

            // DIAGNOSTIC: WE are the only thing that can tell SINTRAN the ND-500 trapped, so when
            // the console prints a trap report the first question is always "did we post one, and
            // with what number". Without this the answer has to be inferred from SINTRAN's own
            // decode, which is exactly how a phantom trap gets mistaken for a real one.
            TrapStopsPosted++;
            LastTrapNumber = trapNumber;
            LastTrapPc = trappingPc;
            LastTrapAddress = trapAddress;

            // The trap-dependent area (HW 0o17+) is GENERATION-SPECIFIC - settled
            // 2026-08-11 by carving the ND500 writer at CS 011271-011337 of
            // CONT-STORE-10611 (CARVE-ANSWER-ND500-TRAPWRITER-S2-CONTROL-2026-08-11):
            // the header above is identical on both generations, the fault
            // parameters are not.
            if (Generation == Nd500Generation.ND500)
            {
                if (trapNumber == 0x26)
                {
                    // ND500 46B page fault (011314-011316): fault LA @ 0o17-0o20,
                    // phys segment @ 0o21 with the 12-bit mask 7777B (DCINHLL-based,
                    // one bit narrower than B30's CAP mask), composed status ONE
                    // halfword @ 0o22 = TRAPINF<<8 | subtype. HW 0o23 is NOT written.
                    host.WriteNd100Word(msgBase + 0x0F * 2, (ushort)(trapAddress >> 16));
                    host.WriteNd100Word(msgBase + 0x10 * 2, (ushort)(trapAddress & 0xFFFF));
                    host.WriteNd100Word(msgBase + 0x11 * 2, (ushort)(physicalSegment & 0x0FFF));
                    // Subtype byte only: the ND500 subtype enumeration (codes
                    // 6/7/10B data-side, +100B = bit 6 = program side, built at
                    // CS 011140-011145) is a DIFFERENT code set than the MMWHERE
                    // nibble this emulator latches (0xD/0xE/0xF). Bit 6 (program)
                    // aligns exactly; the low-code mapping is uncarved, so the
                    // TRAPINF high byte stays 0 and the low byte carries the
                    // latched MMWHERE+MMINST - partial value, correct slot [INFERRED].
                    // TRANSLATE THE FAULT KIND INTO THE ND500 SUBTYPE ENUMERATION.
                    //
                    // This slot used to carry `mmsStatus & 0xFF` raw, i.e. THIS emulator's MMWHERE
                    // nibble (0xD zero-PST, 0xE zero-1st-level-PTE, 0xF zero-2nd-level-PTE). Those
                    // are not ND500 subtype codes, so SINTRAN was handed a value that names no
                    // fault kind it knows.
                    //
                    // CARVED from the ND500 store (CONT-STORE-10611, 8192 x 18 bytes) at the
                    // subtype builder 011140-011145 - last byte of each 144-bit word is the
                    // constant OR'd into AM#27:
                    //   011140: 06   011143: 46   (= 106B)
                    //   011141: 07   011144: 47   (= 107B)
                    //   011142: 08   011145: 48   (= 110B)
                    // So: data-side 6/7/10B, instruction-side +100B, and the +100B IS bit 6
                    // (0x06 | 0x40 = 0x46). Matches CARVE-ANSWER-ND500-TRAPWRITER-S2-CONTROL-
                    // 2026-08-11 section 2.4. [V - read out of the real image]
                    //
                    // Our MM_INST is already 0x40, so the side bit needs no translation - only the
                    // low nibble does.
                    //
                    // WHICH NIBBLE MAPS TO WHICH CODE IS *NOT* CARVED. [D]
                    // The three builder words are adjacent and our three fault kinds fall in the
                    // same escalating order (PST -> 1st level -> 2nd level), which is suggestive
                    // and nothing more - "adjacency is not dispatch" has produced a wrong answer on
                    // this project before. Naming the branches that reach 011140/011141/011142
                    // would settle it and needs the ND500 144-bit field definitions, which we do
                    // not have (the field JSON we have is the 128-bit B30 word).
                    //
                    // It is an experiment because the outcome is informative either way: SINTRAN
                    // either starts mapping the faulted page or it does not.
                    // 2026-08-25: THE BRANCHES THAT REACH 011140/011141/011142 ARE NOW READ.
                    // The "we do not have the ND500 field definitions" note above is stale -
                    // CONT-STORE-10611.LISTING.TXT disassembles the ND500 144-bit word losslessly,
                    // so the selector is directly readable. What it says:
                    //
                    //   011126/ AND DSTS0   BM#4   COND,MZRO NEXT SET ;
                    //   011127/ AND DCINHLL BM#27  C,SEQ JMP  F,NEXT 11140  = code 6
                    //   011130/ AND DCINHLL BM#6   C,SEQ NEXT F,JMP  11141  = code 7
                    //   011131/                    C,SEQ JMP  F,NEXT 11142  = code 10B
                    //   (011133-011137 mirror it for the instruction side: 106B/107B/110B)
                    //
                    // MIND THE ONE-WORD CONDITION DELAY - each branch tests the word BEFORE it.
                    // ND-05.012.01 (Micro Program Guide) p.834 on C,SEQ: "Result of a condition set in
                    // a PRECEDING micro instruction ... determines true or false sequence when C,SEQ is
                    // used. When delayed sequence (C,SEQD) is used, the test condition may be set in
                    // CURRENT or a preceding micro instruction." All three words here use plain C,SEQ,
                    // so the condition is the preceding word's, never their own. Pairing each AND with
                    // the branch in its own word is the naive reading and it is WRONG - it also leaves
                    // 011126 and 011133 as dead words whose flags nobody consumes, which in a
                    // hand-written 8K store is not credible. Shifted, every word is consumed once:
                    //
                    //   code 6   / 106B  <- DSTS0 / ISTS0 bit 4   (a STATUS register)
                    //   code 7   / 107B  <- DCINHLL / ICINHLL bit 27
                    //   code 10B / 110B  <- DCINHLL / ICINHLL bit 6
                    //
                    // Either way the load-bearing conclusion is the same and is not in doubt: the
                    // subtype is a function of REGISTER BITS, NOT of which page-table level came back
                    // zero. The old "escalating order is suggestive" guess mapped our MMWHERE nibble
                    // onto codes the hardware derives from unrelated state; that it worked for three of
                    // four cases was luck. (Name caution, still standing: ND-30.013.02 defines
                    // DCINHLL/ICINHLL as 14-bit CACHE-INHIBIT PAGE LIMIT registers, so the label on the
                    // 7-vs-10B selector is not trusted. Under the shifted reading code 6 comes from
                    // DSTS0 bit 4, which IS a plausible fault-status register.)
                    //
                    // WHO SETS THESE BITS: NOBODY IN THE STORE. A sweep of all 8192 words, separating
                    // the DEST field from the SOURCE field, finds ZERO writers for every one of them -
                    // DSTS0 0/2 refs as dest, ISTS0 0/2, DCINHLL 0/9, ICINHLL 0/6, TRAPINF 0/14. The
                    // microcode only ever READS them, so they are HARDWARE-SUPPLIED inputs composed by
                    // the memory-management hardware and presented at fault time. (Anchor the pattern
                    // to the field when checking this: a bare "D,DSTS0" also matches the tail of the
                    // SOURCE spelling "A,XD,DSTS0" and reports two writers where there are none.) [V]
                    //
                    // WHY THE ARM MATTERS - IT IS NOT A REPORT FORMAT, IT IS WHICH ENGINE RUNS. [V]
                    // 011170 (codes 6/7) and its mirror 011213 do exactly one thing: marshal a full
                    // report, gathering DSTS0/DRADDR/LARG/DSTS1/DSTS2 into AL#30-34 for the ND-100.
                    // 011146 (code 10B) is a different routine that pre-checks S2 bit 0, TE, S1 and
                    // bit 31, tests the side bit at 011154, and can reach 011232 - whose DESTINATION is
                    // TRAPCLR, the microcode CLEARING THE TRAP AND RESUMING with nothing sent to the
                    // ND-100 at all. TRAPCLR is NOT reachable from 011170.
                    // So sending a demand-page fault down the 6 arm asks for a status report to be
                    // built for a condition that arm has no resolution path for: the fault gets
                    // DESCRIBED and never FIXED. That is precisely the observed failure - same page
                    // refaulting forever with the PC frozen. This change routes it to the arm that can
                    // actually resolve it. ([D] for the precise semantics of 011146's local exits -
                    // branch structure read, not simulated.)
                    //
                    // THE DURABLE FIX, NOT DONE HERE: because the subtype picks the ENGINE, a hardcoded
                    // subtype is a standing guess about which engine should run for every future fault
                    // kind. It is right for zero-PST now. Composing the hardware bits above and letting
                    // the microcode's own selector choose is the version that keeps being right.
                    //
                    // ── 2026-09-28: THE NAME CAUTION ABOVE IS RESOLVED, AND TWO OF THE THREE SELECTOR
                    // INPUTS ARE ALREADY MODELLED. That makes the durable fix a good deal closer than
                    // this comment implies.
                    //
                    // DCINHLL/ICINHLL is an ALIAS for the MM STATUS word on this machine, not a
                    // cache-inhibit limit register. Appendix A's own alias row reads "ICINHLL / IMM
                    // STATUS", and CpuND500UC.ReadA implements 631B/651B by returning Imm.Sts / Dmm.Sts
                    // (see AselXdIcInhLl / AselXdDcInhLl). So the selector bits resolve as:
                    //
                    //   code 6   <- DSTS0 bit 4   = MWTR, and MmsChannel.Sts0 already computes exactly
                    //                               that: (Sts & StsMwtr) != 0 ? 1u << 4 : 0u
                    //   code 10B <- DMSTS bit 6   = TSEF, "1 = TSB-fault" (NEC-01 §3.17.8.2) - modelled,
                    //                               documented, and set by LatchFault on every TSB miss
                    //   code 7   <- DMSTS bit 27  = the ONLY unknown. NEC-01's table stops at bit 26
                    //                               (TSQ0-2), so bit 27 is undocumented in what we have.
                    //
                    // And the resolution semantics line up with that reading: the arm selected by TSEF
                    // (10B) is the one that can reach TRAPCLR and RESUME - which is exactly the
                    // resolvable demand-page case - while the arm selected by a plain locked MM trap (6)
                    // is the one that only builds a report. The mapping is not arbitrary.
                    //
                    // NOT IMPLEMENTED HERE, deliberately: composing the selector changes which microcode
                    // arm services a fault, on the env-gated boot path, and MWTR is set for every MM trap
                    // (it is the OR of bits 6,7,9,10,23) - so whether TSEF should WIN over MWTR when both
                    // stand is a priority question this note does not settle. Carve bit 27 and the
                    // priority together; two of the three inputs are waiting.
                    //
                    // The continuations differ, and that is the actionable part:
                    //   data 6 and 7  -> 011170  } gather DSTS0/DRADDR/LARG into AL#30-33
                    //   inst 106/107/110 -> 011211 } = build a FULL fault report
                    //   data 10B      -> 011146    = a different, shorter routine (S2 bit 0, SARG/TE/S1)
                    //
                    // AN EXPERIMENT WAS RUN HERE AND REVERTED - DO NOT RE-RUN IT. [2026-08-25]
                    //
                    // On the data side this mapping was changed D -> 10B, on the argument that
                    // "data-side 6 is never serviced". BOTH the argument and the change are dead:
                    //
                    //  - THE ARGUMENT WAS FALSE. The full fault census of a PASSING cpu-stat run shows
                    //    one data-side code-D fault on EACH of psn 12, 13 and 14, every one serviced
                    //    and followed by code-F faults on that segment (which can only happen once the
                    //    PST entry exists). Subtype 6 is serviced fine. The claim came from reading a
                    //    truncated  in which those single-instance rows fell
                    //    below the cut.
                    //  - THE CHANGE WAS UNNECESSARY. The real defect was ONE INSTRUCTION RAISING MANY
                    //    PAGE FAULTS (see the guard in CpuND500.MMU.cs TriggerPageFault). With that
                    //    guard in place and this mapping back at 6, LED-FORTRAN-A01 produces an
                    //    IDENTICAL fault census and reaches exactly the same point. Measured both ways.
                    //
                    // Why 6 looked guilty: LED's INIT raised 16 faults for one instruction and drowned
                    // the swapper, while cpu-stat's instructions raised one each. The subtype was never
                    // the discriminator - the fault COUNT was.
                    uint where = mmsStatus & 0x0Fu;                 // MMWHERE nibble
                    uint sideBit = mmsStatus & 0x40u;               // MM_INST - already ND500 bit 6
                    bool isInstructionSide = sideBit != 0;
                    // The MMWHERE -> subtype mapping lives in Nd500PageFaultSubtype, shared with
                    // the DMEMRD/DMEMWR page-fault record (NoteDmemPageFault).
                    ushort subtype = Nd500PageFaultSubtype(where);
                    // THE WRITE BIT - bit 9 (0x0200) of this status halfword. [V - carved 2026-09-18
                    // from the CONSUMER, SWAPPER-K01 page-fault handler idx 10, worker 1000042045]
                    //
                    // The swapper decides "was this fault a WRITE?" from this very halfword:
                    //   1000044233  w test $1000436554        ; status-format select (0 = this, classic, format)
                    //   1000044377  h2 getbi r.44,$11         ; request +0o44 = link.22, bit 0o11 = 9
                    //   1000044411  w move ...,$1000246414    ; -> the swapper's global write-fault flag
                    // (the other format takes bits 31-29 of the 32-bit word and accepts classes 1,2,5,7 -
                    // the write classes - so the meaning of the flag is not in doubt.)
                    // $1000246414 has ONE reader, 1000022114, directly in front of the MON 377B request
                    // whose function cell is 4 = LALLOPAGE "allocate a new page to a file".
                    //
                    // This slot used to carry subtype|side only, high byte always 0, so EVERY fault was
                    // reported as a read. A store into a fresh page of an empty indexed file (CONVERT-DOM's
                    // 0-page :DOM output) was therefore handled as a read of a page that does not exist:
                    // page-in, no disk block, NO SUCH PAGE - and LALLOPAGE was never requested (measured 0x).
                    // mmsStatus bits 31-29 carry the access class composed by the CPU bridge
                    // (100 read / 101 write, CARVE-ANSWER-TRAP-RECORD-OFFSETS-AND-MMS-BITS section 0.4).
                    bool isWriteFault = IsWriteAccessClass(mmsStatus);
                    ushort writeBit = isWriteFault ? (ushort)0x0200 : (ushort)0;
                    host.WriteNd100Word(msgBase + 0x12 * 2, (ushort)(subtype | sideBit | writeBit));

                    // CENSUS THE RECORD WE JUST POSTED - see PageFaultCensusReport. Recorded here
                    // rather than at the MMU fault site on purpose: this is the value SINTRAN
                    // actually receives, after the nibble-to-ND500-code mapping. A census taken
                    // before the mapping would describe our internal nibble and could not answer
                    // the question it exists for.
                    _pageFaultRecordsPosted++;
                    string censusKey = "subtype=" + System.Convert.ToString(subtype | sideBit, 8) + "B"
                        + " side=" + (isInstructionSide ? "inst" : "data")
                        + " where=0x" + where.ToString("X")
                        + " psn=" + physicalSegment;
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
                    _pageFaultRing[slot].Psn = physicalSegment;
                    _pageFaultRing[slot].SubtypeWithSide = (ushort)(subtype | sideBit);
                    _pageFaultRing[slot].IsInstruction = isInstructionSide;
                    _pageFaultRing[slot].Where = where;
                    _pageFaultRing[slot].TrappingPc = trappingPc;
                    _pageFaultRing[slot].WriteBit = isWriteFault;
                    _pageFaultRingNext++;
                }
                else if (trapNumber == 0x24)
                {
                    // 44B PROTECT VIOLATION. The comment that used to sit here said this
                    // emulator's CPU "never posts 44B/51B". It does now - measured on cpu-stat:
                    //
                    //   TRAP 44B pc=0x08000010 addr=0x0000000C mms=0xA0000008 psn=0
                    //
                    // a WRITE to segment 0 offset 12 with MM_ZEROCAP (zero capability). That is
                    // architecturally correct behaviour, not a phantom: segment 0 really is
                    // segment 0 on this machine. The current-segment substitution the manual
                    // describes is INERT here - CSEG is never read anywhere in the 8192-word
                    // store, 012136B force-zeroes bits 0-4, and the walker takes the segment
                    // from the logical address (012075B). [V, ND500-MECHANISM-MODEL.md
                    // "SEGMENT 0 - two readings, and both are true"]
                    //
                    // With no fault parameters written, link.17+ kept whatever stale halfwords
                    // the message last held, and SINTRAN printed them faithfully:
                    //   "Logical address (failing reference):  0   2600103B"   <- garbage
                    // The page-fault class hid this because there P and the failing address
                    // happened to be equal; here they differ and the garbage is visible.
                    //
                    // THE ND500 44B/51B RECORD IS NOT THE B30 ONE. The first attempt here
                    // used section 0.3 of CARVE-ANSWER-TRAP-RECORD-OFFSETS-AND-MMS-BITS, whose
                    // microwords (013536...) are B30 addresses. CARVE-ANSWER-ND500-TRAPWRITER-
                    // S2-CONTROL-2026-08-11 explicitly CORRECTS that: "the trap-dependent area
                    // does NOT match B30 - the 'identical layout' inference is corrected".
                    // The ND500 writer is at CS 011331 and lays out 7 slots:
                    //
                    //   17-20  real (physical) address
                    //   21-22  LOGICAL address      <- LA lives here, NOT at 17-20
                    //   23     DSTS1/2 composite    24  DSTS0
                    //   25-26  loop state           27-30  DCINHLL
                    //   31     composed status
                    //
                    // Measured proof of the correction: with the LA written at 17-20 and the
                    // MMS word at 21-22, SINTRAN printed the failing reference as "24 10B" -
                    // which is 0xA0000008 (the MMS word) decoded as an address, seg 0xA0000008
                    // >> 27 = 24B, offset 8 = 10B. It was reading 21-22 as the LA all along.
                    //
                    // Only the LA and the composed status can be filled: the physical address,
                    // DSTS0/1/2, loop state and DCINHLL are hardware registers this emulator
                    // does not model. Those slots are written ZERO rather than left holding a
                    // previous message's halfwords - a zero reads as "not collected", stale
                    // data reads as a measurement, which is exactly how "0 2600103B" appeared.
                    host.WriteNd100Word(msgBase + 0x0F * 2, 0); // 17-20 real address
                    host.WriteNd100Word(msgBase + 0x10 * 2, 0);
                    host.WriteNd100Word(msgBase + 0x11 * 2, (ushort)(trapAddress >> 16)); // 21-22 LA
                    host.WriteNd100Word(msgBase + 0x12 * 2, (ushort)(trapAddress & 0xFFFF));
                    host.WriteNd100Word(msgBase + 0x13 * 2, 0); // 23 DSTS1/2
                    host.WriteNd100Word(msgBase + 0x14 * 2, 0); // 24 DSTS0
                    host.WriteNd100Word(msgBase + 0x15 * 2, 0); // 25-26 loop state
                    host.WriteNd100Word(msgBase + 0x16 * 2, 0);
                    host.WriteNd100Word(msgBase + 0x17 * 2, 0); // 27-30 DCINHLL
                    host.WriteNd100Word(msgBase + 0x18 * 2, 0);
                    // 31 composed status - same partial value the 46B path writes: high byte 0
                    // (ND500 subtype enumeration uncarved), low byte the latched MMWHERE+MMINST.
                    host.WriteNd100Word(msgBase + 0x19 * 2, (ushort)(mmsStatus & 0xFF));
                }
                // else: NO fault parameters. Carved: only 46B and {44B,51B} carry
                // them on ND500. 51B still has no writer here - it has the same
                // 7-slot GEN3 record as 44B above, but this CPU does not post it.
                // 25B-27B carry the LL register + ctx[124B] (not modeled either);
                // 45B and everything else get nothing - matching the real
                // microcode for every trap this emulator can produce.

                AnswerActiveProcessMessage(msgBase);
#if DEBUG_DETAIL
                host.ServicerLog($"MAILBOX TRAP-STOP @word 0x{msgBase >> 1:X6}: TRAPCODE TRAPN={System.Convert.ToString(trapNumber, 8)}B " +
                    $"P=0x{trappingPc:X8} fault=0x{trapAddress:X8} - answered in place (ND500 record)");
#endif
                return true;
            }

            // B30 ND-5000 layouts (CARVE-ANSWER-TRAP-RECORD-OFFSETS-AND-MMS-
            // BITS-2026-08-11): fault LA @ 0o17-0o20 for ALL stop traps.
            host.WriteNd100Word(msgBase + 0x0F * 2, (ushort)(trapAddress >> 16));
            host.WriteNd100Word(msgBase + 0x10 * 2, (ushort)(trapAddress & 0xFFFF));

            if (trapNumber == 0x26)
            {
                // Page fault 46B (TRAP_GEN4 layout): physical segment @ 0o21,
                // MMS status @ 0o22-0o23. (PHYS is collected but never written
                // by the real microcode; WR is not read on this path.)
                host.WriteNd100Word(msgBase + 0x11 * 2, physicalSegment);
                host.WriteNd100Word(msgBase + 0x12 * 2, (ushort)(mmsStatus >> 16));
                host.WriteNd100Word(msgBase + 0x13 * 2, (ushort)(mmsStatus & 0xFFFF));

                // CENSUS THE ND-5000 RECORD TOO. Added 2026-09-04; before that the census and
                // the ring were incremented ONLY inside the `Generation == ND500` arm above, so
                // on the octobus/ND-5000 lane both read ZERO no matter how many page faults were
                // posted - and the report said "page-fault records posted: 0 - NO 46B records
                // posted at all", which reads as a measurement and is a category error.
                //
                // That zero was quoted as evidence for weeks (BUGS.md B16). A confident 0 from an
                // instrument that cannot see the mechanism is worse than no instrument, because
                // nothing about it looks broken.
                //
                // THE KEY IS DELIBERATELY DIFFERENT FROM THE ND-500 ONE. The ND-500 arm maps the
                // MMWHERE nibble to an ND-500 subtype (D->6, E->7, F->10B) and keys on that. This
                // path writes the RAW MMS status instead - there is no subtype in the B30 record -
                // so keying it as "subtype=" would label a raw nibble with a mapped name and
                // invite exactly the wrong comparison between the two lanes. It says `raw where=`
                // because that is what the ND-5000 report carries.
                _pageFaultRecordsPosted++;
                uint where5000 = mmsStatus & 0x0Fu;                 // MMWHERE nibble
                uint sideBit5000 = mmsStatus & 0x40u;               // MM_INST
                bool isInstructionSide5000 = sideBit5000 != 0;
                string censusKey5000 = "ND5000 raw where=0x" + where5000.ToString("X")
                    + " side=" + (isInstructionSide5000 ? "inst" : "data")
                    + " psn=" + physicalSegment;
                PageFaultCensusEntry bucket5000;
                if (!_pageFaultCensus.TryGetValue(censusKey5000, out bucket5000))
                {
                    bucket5000 = new PageFaultCensusEntry();
                    _pageFaultCensus[censusKey5000] = bucket5000;
                }
                bucket5000.Count++;
                int seen5000;
                bucket5000.Addresses.TryGetValue(trapAddress, out seen5000);
                bucket5000.Addresses[trapAddress] = seen5000 + 1;

                int slot5000 = _pageFaultRingNext % _pageFaultRing.Length;
                _pageFaultRing[slot5000].Seq = _pageFaultRecordsPosted;
                _pageFaultRing[slot5000].EventSeq = Nd500EventClock.Peek();
                _pageFaultRing[slot5000].TrapAddress = trapAddress;
                _pageFaultRing[slot5000].Psn = physicalSegment;
                // No subtype exists on this path - store the raw nibble with the side bit so the
                // ring cannot be misread as carrying a mapped ND-500 subtype.
                _pageFaultRing[slot5000].SubtypeWithSide = (ushort)(where5000 | sideBit5000);
                _pageFaultRing[slot5000].IsInstruction = isInstructionSide5000;
                _pageFaultRing[slot5000].Where = where5000;
                _pageFaultRing[slot5000].TrappingPc = trappingPc;
                // The raw MMS word carries the access class in bits 31-29 (100 read / 101 write);
                // the write classes are 1,2,5,7 - same rule as the ND-500 arm.
                {
                    uint accessClass5000 = (mmsStatus >> 29) & 7u;
                    _pageFaultRing[slot5000].WriteBit =
                        accessClass5000 == 1 || accessClass5000 == 2 || accessClass5000 == 5 || accessClass5000 == 7;
                }
                _pageFaultRingNext++;
            }
            else
            {
                // All other stop traps (TRAP_GEN3+3B/3C layout): MMS status @
                // 0o21-0o22; phys addr @ 0o23-0o24, phys seg @ 0o25, WR @ 0o26,
                // ASTS @ 0o27, BADAP @ 0o30 stay 0 = "not collected" until the
                // CPU exposes them (identities pinned by the SRF record order
                // {STS,LA,PHYS,CAP,WR} + the ND-05.017.01 decoded dump).
                host.WriteNd100Word(msgBase + 0x11 * 2, (ushort)(mmsStatus >> 16));
                host.WriteNd100Word(msgBase + 0x12 * 2, (ushort)(mmsStatus & 0xFFFF));
                host.WriteNd100Word(msgBase + 0x15 * 2, physicalSegment);
            }

            AnswerActiveProcessMessage(msgBase);
#if DEBUG_DETAIL
            host.ServicerLog($"MAILBOX TRAP-STOP @word 0x{msgBase >> 1:X6}: TRAPCODE TRAPN={System.Convert.ToString(trapNumber, 8)}B " +
                $"P=0x{trappingPc:X8} fault=0x{trapAddress:X8} - answered in place");
#endif
            return true;
        }

        /// <summary>
        /// Shared stop-answer tail: N5STA := 3 with power-fail bits preserved,
        /// the Samson GIVEINT tail when a header is configured, AnswerWritten,
        /// and the active-message slot cleared (the process has stopped).
        /// </summary>
        private void AnswerActiveProcessMessage(uint msgBase)
        {
            uint staAddr = msgBase + (uint)(N5MessageOffsets.N5STA * 2);
            ushort staHighBits = (ushort)(host.ReadNd100Word(staAddr) & 0xE000);

            uint headerBase = host.MailboxHeaderBase;
            if (headerBase == 0)
            {
                AnswerNoMailboxHeader++;
                host.WriteNd100Word(staAddr, (ushort)(staHighBits | (ushort)N5MessageStatus.Answer));
            }
            else
            {
                bool taken = false;
                for (int attempt = 0; attempt < 10000; attempt++)
                {
                    if (host.TryTakeSemaphore(headerBase))
                    {
                        taken = true;
                        break;
                    }
                }

                // COUNT THE SPIN OUTCOME (2026-08-30). Until now this was a bare bool: when
                // 10000 attempts failed we went on to write the answer and mutate the ring
                // WITHOUT the lock, and nothing said so - not even under DEBUG_DETAIL. An
                // unlocked ring insert races the ND-100 producer (ITOFIFOQ) on X5FYL, so a
                // lost answer looks exactly like "the other side never came back", which is
                // the wrong conclusion to draw about someone else's code.
                if (taken)
                {
                    AnswerSemaphoreTaken++;
                }
                else
                {
                    AnswerSemaphoreNotTaken++;
                    if (AnswerSemaphoreNotTaken == 1)
                        host.ServicerLog("MAILBOX ANSWER: X5SEM NOT TAKEN after 10000 attempts - "
                            + "writing the answer and inserting into the ring UNLOCKED. First "
                            + "occurrence; MonitorAnswerPathReport carries the whole-run count.");
                }

                host.WriteNd100Word(staAddr, (ushort)(staHighBits | (ushort)N5MessageStatus.Answer));
                AnswerRingInsert(headerBase, msgBase);
                if (taken)
                    host.ReleaseSemaphore(headerBase);
            }

            SetActiveProcessMessage(0, "cleared");
            host.AnswerWritten(msgBase);
        }

        /// <summary>
        /// GIVEINT's ring insert [V microcode 025425-025437, pseudocode §3.1b]:
        /// slot[X5FYL] := the answered message's ND-100 WORD address (4-byte slots,
        /// same stride as ITOFIFOQ's activation inserts); X5FYL := (X5FYL+1) mod
        /// X5MXF with wrap to 0; ring-FULL check against X5HEN skips the insert
        /// but still lets the interrupt fire (GIVEINT 025435: full -&gt; GIVEINT1).
        /// The X5FIF ring is a SHARED notification FIFO - two producers (ND-100 at
        /// activation via ITOFIFOQ, this path at answer) under one X5SEM; XN500's
        /// X5HEN walk is the status-driven consumer, so duplicates are harmless.
        /// Caller holds X5SEM. Header offsets in WORDS: X5HEN=3, X5FYL=4, X5MXF=5,
        /// X5FIF(32-bit ring base)=6-7 [NPL-V]. These header offsets are byte-identical
        /// to the microcode's SYS_DATAF/GIVEINT reads: X5HEN@+0x06, X5FYL@+0x08,
        /// X5MXF@+0x0A, X5FIF@+0x0C (MAILBOX-MICROCODE-PSEUDOCODE.md 3.1b [V]).
        ///
        /// The ring BASE and the stored slot pointer use the TRANSPORT convention
        /// (generation seam), NOT a fixed WORD-address shift: GIVEINT loads
        /// ringbase = srf[2002] (FIFOB) and uses it DIRECTLY as a byte address in the
        /// flat 5MPM window (slot = ringbase + fill*4), and stores the message's byte
        /// address into the slot [V vs the microword CpuND5000UC - MailboxIdleTests asserts
        /// RingBase slot0 == the message byte address, X5FYL -&gt; 1]. So ND500 3022 keeps
        /// word&lt;&lt;1 (ResolveMailboxLink/ToMailboxLink) while octobus is byte-identity.
        /// [finding #3 reconciled 2026-07-21]
        /// </summary>
        private void AnswerRingInsert(uint headerBase, uint msgBase)
        {
            ushort hen = host.ReadNd100Word(headerBase + 3 * 2);
            ushort fyl = host.ReadNd100Word(headerBase + 4 * 2);
            ushort mxf = host.ReadNd100Word(headerBase + 5 * 2);
            uint ringHi = host.ReadNd100Word(headerBase + 6 * 2);
            uint ringLo = host.ReadNd100Word(headerBase + 7 * 2);
            uint ringWordAddr = (ringHi << 16) | ringLo;

            if (mxf == 0 || ringWordAddr == 0 || ringWordAddr == 0xFFFFFFFF)
            {
                // ALWAYS COUNTED (2026-08-30). This was DEBUG_DETAIL-only, so in an ordinary
                // build the answer silently never reached the ring and the run still read as
                // healthy. The insert is the ONLY thing that tells XN500 WHICH message was
                // answered, so skipping it is not a detail.
                AnswerRingSkippedNotInit++;
                if (AnswerRingSkippedNotInit == 1)
                    host.ServicerLog($"MAILBOX ring NOT INITIALIZED (X5MXF={mxf} X5FIF=0x{ringWordAddr:X8})"
                        + " - answer insert SKIPPED. First occurrence.");
                return;
            }

            ushort nextFyl = (ushort)(fyl + 1 >= mxf ? 0 : fyl + 1);
            if (nextFyl == hen)
            {
                // Ring full: the microcode skips the insert and still interrupts
                // (GIVEINT 025435 -> GIVEINT1) - XN500 will drain on the interrupt.
                // ALWAYS COUNTED (2026-08-30): matching the microcode is a reason this is
                // SURVIVABLE, not a reason to hide it. If it happens at all, XN500 is
                // draining slower than we answer, and that is a finding in its own right.
                AnswerRingSkippedFull++;
                if (AnswerRingSkippedFull == 1)
                    host.ServicerLog($"MAILBOX ring FULL (X5FYL={fyl} X5HEN={hen} X5MXF={mxf})"
                        + " - answer insert skipped, interrupt still fires. First occurrence.");
                return;
            }

            // Ring base via the TRANSPORT seam, NOT a hardcoded word<<1: GIVEINT uses
            // srf[2002] (FIFOB) directly as a byte address in the flat 5MPM window (octobus),
            // whereas ND500 3022 word-addresses it. host.ResolveMailboxLink is the same
            // resolver X5BEX/LINK use (octobus = byte identity, ND500 = <<1). Applying the
            // ND500 shift on the octobus path put the slot at 2x the address the microcode
            // wrote - the finding #3 divergence. [V vs CpuND5000UC - MailboxIdleTests, 2026-07-21]
            uint ringBaseByte = host.ResolveMailboxLink(ringWordAddr);
            uint slotByte = ringBaseByte + (uint)(fyl * 4); // 4-byte slots [V stride]
            // The stored answer pointer uses the TRANSPORT convention (generation seam): 3022 = word>>1,
            // octobus = window-relative byte offset (matches X5BEX). [V 2026-07-21]
            uint msgWordAddr = host.ToMailboxLink(msgBase);
            host.WriteNd100Word(slotByte, (ushort)(msgWordAddr >> 16));
            host.WriteNd100Word(slotByte + 2, (ushort)(msgWordAddr & 0xFFFF));
            host.WriteNd100Word(headerBase + 4 * 2, nextFyl);
            AnswerRingInserted++;
        }

#if DEBUG_DETAIL
        /// <summary>
        /// Diagnostic hex dump of the first <paramref name="count"/> ND-100 words at an
        /// emulator byte address, for the 13B/14B content traces. Debug builds only.
        /// </summary>
        private string DumpWords(uint byteAddress, int count)
        {
            var sb = new System.Text.StringBuilder(count * 5 + 2);
            sb.Append('[');
            for (int i = 0; i < count; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(host.ReadNd100Word(byteAddress + (uint)(i * 2)).ToString("X4"));
            }
            sb.Append(']');
            return sb.ToString();
        }
#endif

        /// <summary>Symbolic name for a MICFU code (octal shown for the unknowns).</summary>
        public static string MicfuName(ushort micfu)
        {
            switch ((N5MicroFunction)micfu)
            {
                case N5MicroFunction.ReadMicroVersion: return "3RMICV(1) read-micro-version";
                case N5MicroFunction.MessageToSwapper: return "3SWMESS(5) to-swapper";
                case N5MicroFunction.ResidentRead: return "RESIRD(13B) resident-read";
                case N5MicroFunction.ResidentWrite: return "RESIWR(14B) resident-write";
                case N5MicroFunction.CacheControl: return "CACHE(12B) cache-clear";
                case N5MicroFunction.ExamineRegister: return "3EXAR(16B) examine-register";
                case N5MicroFunction.DepositRegister: return "3DEPR(17B) deposit-register";
                case N5MicroFunction.RegisterRead: return "3RREG(20B) register-read";
                case N5MicroFunction.RegisterWrite: return "3WREG(21B) register-write";
                case N5MicroFunction.StartProcessZero: return "STARTP0(22B) start-swapper";
                case N5MicroFunction.StartProcess: return "3START(23B) start-process";
                case N5MicroFunction.MonitorCallContinue: return "3MONCO(24B) mon-call-continue";
                case N5MicroFunction.TrapContinue: return "3TRACO(25B) trap-continue";
                case N5MicroFunction.WaitMonitorCall: return "3WMONCO(26B) wait-mon-call";
                case N5MicroFunction.FileTransfer: return "3FITRNSF(27B) file-transfer";
                case N5MicroFunction.Mono: return "3MONO(34B)";
                case N5MicroFunction.ReadPRegister: return "3RPREG(44B) read-P-reg";
                // The physical/data/instruction-memory block-copy family. These ARE serviced
                // (PerformOctobusBlockCopy on Samson) but had no names here, so a perfectly
                // healthy octobus run logged "MICFU=0x19 UNKNOWN(31B)" thirteen times and looked
                // like an unimplemented message. A trace that cries wolf costs an investigation.
                case N5MicroFunction.DataMemoryRead: return "DMEMRD(10B) data-memory-read";
                case N5MicroFunction.DataMemoryWrite: return "DMEMWR(11B) data-memory-write";
                case N5MicroFunction.PhysicalRead: return "PHYSRD(30B) physical-read";
                case N5MicroFunction.PhysicalWrite: return "PHYSWR(31B) physical-write";
                case N5MicroFunction.InstructionMemoryWrite: return "IMEMWR(35B) instr-memory-write";
                default: return $"UNKNOWN({System.Convert.ToString(micfu, 8)}B)";
            }
        }

        /// <summary>
        /// Decode a 5MPM mailbox message header for the trace log - every SYMBOL-grade
        /// field by name (offsets per N5MessageOffsets), values in octal like SINTRAN docs.
        /// </summary>
        public string DecodeMailboxMessage(uint msgByteBase)
        {
            ushort sta = host.ReadNd100Word(msgByteBase + (uint)(N5MessageOffsets.N5STA * 2));
            ushort sende = host.ReadNd100Word(msgByteBase + (uint)(N5MessageOffsets.SENDE * 2));
            ushort x5cpu = host.ReadNd100Word(msgByteBase + (uint)(N5MessageOffsets.X5CPU * 2));
            ushort x5act = host.ReadNd100Word(msgByteBase + (uint)(N5MessageOffsets.X5ACT * 2));
            ushort micfu = host.ReadNd100Word(msgByteBase + (uint)(N5MessageOffsets.MICFU * 2));
            ushort n500a = host.ReadNd100Word(msgByteBase + (uint)(N5MessageOffsets.N500A * 2));
            ushort stopr = host.ReadNd100Word(msgByteBase + (uint)(N5MessageOffsets.STOPR * 2));
            ushort numpa = host.ReadNd100Word(msgByteBase + (uint)(N5MessageOffsets.NUMPA * 2));
            ushort mcno = host.ReadNd100Word(msgByteBase + (uint)(N5MessageOffsets.MCNO * 2));
            ushort trapn = host.ReadNd100Word(msgByteBase + (uint)(N5MessageOffsets.TRAPN * 2));

            string staName = (sta & 0x1FFF) switch
            {
                0 => "FREE(0)",
                1 => "MSGN500(1)",
                2 => "WAITING(2)",
                3 => "ANSWER(3)",
                4 => "5ERANSWER(4)",
                _ => $"{System.Convert.ToString(sta & 0x1FFF, 8)}B"
            };

            return $"N5STA={staName} SENDE={System.Convert.ToString(sende, 8)}B " +
                   $"X5CPU={System.Convert.ToString(x5cpu, 8)}B X5ACT={System.Convert.ToString(x5act, 8)}B " +
                   $"MICFU={MicfuName(micfu)} N500A={System.Convert.ToString(n500a, 8)}B " +
                   $"STOPR={System.Convert.ToString(stopr, 8)}B NUMPA={System.Convert.ToString(numpa, 8)}B " +
                   $"MCNO={System.Convert.ToString(mcno, 8)}B TRAPN={System.Convert.ToString(trapn, 8)}B";
        }
    }
}
