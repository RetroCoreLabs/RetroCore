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
    /// Microcode ground truth: ND5000UC/microcode/MAILBOX-MICROCODE-PSEUDOCODE.md.
    ///
    /// THREADING (architecture §3.2): this class is single-threaded by construction,
    /// like the microcode it replaces — one servicer + one CPU per instance, all
    /// calls on the servicer's (CPU's) thread. Cross-thread synchronization is the
    /// mailbox protocol itself (X5SEM/N5STA/doorbells), owned by the hosts.
    /// </summary>
    public sealed partial class Nd500MicrocodeServicer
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

        /// <summary>The lines written about the messages, oldest first; the oldest go when it is full.</summary>
        public System.Collections.Generic.List<string> MessageLog => _trail.MessageLog;

        /// <summary>
        /// One line per 3WREG the servicer has handled - the process it targeted, the register
        /// window, the ND-100 source address and the P value the image carries. Capped at 32.
        /// A single "last one wins" field cannot show whether SINTRAN sent one image or several,
        /// which is exactly the question when a start reads the wrong P.
        /// </summary>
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
        /// When true (the default), a micro-function this servicer cannot service THROWS
        /// instead of being answered 5ERANSWER and forgotten.
        /// </summary>
        /// <remarks>
        /// A silently-errored message is an emulation gap that hides itself: SINTRAN retries
        /// or degrades and the run appears to continue. Turn this off ONLY in a test that is
        /// deliberately exercising the error-answer path itself.
        /// </remarks>
        public bool StrictUnknownMessages { get; set; } = true;

        /// <summary>The message the running process is answered on, or 0 when no process is active.</summary>
        public uint ActiveProcessMessageAddress => _processes.ActiveProcessMessageAddress;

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
            _processes.SetActiveProcessMessage(host.ResolveMailboxLink(viewOffset), "mailbox-link");
        }

        /// <summary>
        /// Physical byte address where the register blocks of the processes start, or 0 when it is
        /// not known. SINTRAN writes it into the control store.
        /// </summary>
        public uint ContextBlockAreaBase
        {
            get => _registerBlocks.ContextBlockAreaBase;
            set => _registerBlocks.ContextBlockAreaBase = value;
        }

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

        // The logs, each a class of its own in the file named after it.
        private readonly PageFaultLog _pageFaults = new PageFaultLog();
        private readonly ChainLog _chain = new ChainLog();
        private readonly DataReadLog _dataReads = new DataReadLog();
        private readonly MessageTrail _trail = new MessageTrail();

        // Copying blocks, and the register blocks of the processes.
        private readonly BlockCopier _copier;
        private readonly RegisterBlocks _registerBlocks;

        // Which message belongs to which process.
        private readonly ProcessMessages _processes;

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

        /// <summary>Number of page-fault records posted to SINTRAN, on either generation.</summary>
        public int PageFaultRecordsPosted => _pageFaults.PageFaultRecordsPosted;

        /// <summary>The last page-fault records posted, in order, newest last.</summary>
        /// <returns>A multi-line report, or a line saying nothing was posted.</returns>
        public string PageFaultRingReport() => _pageFaults.PageFaultRingReport();

        /// <summary>The posted page-fault records counted by kind.</summary>
        /// <returns>A multi-line report, or a line saying nothing was posted.</returns>
        public string PageFaultCensusReport() => _pageFaults.PageFaultCensusReport(Generation);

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

        /// <summary>Reads the fields of a message record in the shared memory.</summary>
        public Nd500MessageReader Messages { get; }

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

        /// <summary>The process now loaded on the CPU, or -1 for none. Set by the bridge that switches process.</summary>
        public int TrapProcessX5Cpu
        {
            get => _processes.TrapProcessX5Cpu;
            set => _processes.TrapProcessX5Cpu = value;
        }

        /// <summary>The message a process was started on, or 0 when it has never been started.</summary>
        /// <param name="x5cpu">Process number.</param>
        /// <returns>Message byte address, or 0.</returns>
        public uint GetProcessMessageAddress(ushort x5cpu) => _processes.GetProcessMessageAddress(x5cpu);

        /// <summary>True when there is a message that a stop can be answered on now.</summary>
        public bool CanAnswerStopOnSomeMessage => _processes.CanAnswerStopOnSomeMessage;

        /// <summary>The message of each process, the loaded process and the active message.</summary>
        /// <returns>A report on one line.</returns>
        public string ProcessMessageMapReport() => _processes.ProcessMessageMapReport();

        /// <summary>Physical byte address in the ND-500 of the register block of a process.</summary>
        /// <param name="x5cpu">Process number.</param>
        /// <returns>The byte address.</returns>
        /// <exception cref="InvalidOperationException">
        /// SINTRAN has not told where the register blocks are.
        /// </exception>
        public uint GetProcessContextAddress(ushort x5cpu) => _registerBlocks.GetProcessContextAddress(x5cpu);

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

        /// <summary>Each block copy that touched the stack fields of a process control block, in order.</summary>
        public List<string> PcbStackFieldLog => _copier.PcbStackFieldLog;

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

        /// <summary>Start of the Domain Information Table as seen from SINTRAN's writes, or 0 when none was seen.</summary>
        public uint ObservedDitBase => _copier.ObservedDitBase;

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

        /// <summary>Number of writes that landed in the trap part of the Domain Information Table.</summary>
        public int ObservedDitWrites => _copier.ObservedDitWrites;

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

        /// <summary>Number of copies whose place in a physical segment could not be found.</summary>
        public int SegmentRelativeResolveFailures => _copier.SegmentRelativeResolveFailures;

        public Nd500MicrocodeServicer(IServicerHost host, Nd500Generation generation = Nd500Generation.ND500)
        {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            Generation = generation;
            Messages = new Nd500MessageReader(this.host);
            _processes = new ProcessMessages(Messages, _trail);
            _copier = new BlockCopier(this.host, _trail);
            _registerBlocks = new RegisterBlocks(this.host);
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

        /// <summary>The block copies done: direction, addresses, count and the first word moved.</summary>
        public IReadOnlyList<string> CopyLog => _copier.CopyLog;

        /// <summary>How many queue walks ended early because a message had started a process.</summary>
        public long WalksStoppedAtExecutingCpu;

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

                _chain.NoteChainVisit(n, msgBase, visitSta, visitMicfu, link, served, afterSta);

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

        /// <summary>
        /// Counts trap stops so the two adjacent page faults at the same PC can be told apart:
        /// they carry no message between them, so without a sequence number a re-entered trap
        /// and a genuinely new instruction look identical in the log.
        /// </summary>
        private int _trapStopSeq;

        private void NoteMessage(string line) => _trail.NoteMessage(line);

        /// <summary>What the walk along the message chain met: the counts, then the last visits.</summary>
        /// <returns>A multi-line report for a harness transcript.</returns>
        public string ChainWalkReport() => _chain.ChainWalkReport();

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

        /// <summary>The "read data memory" messages of the whole run: how many, the first and the last.</summary>
        /// <returns>A report on one line.</returns>
        public string DmemrdReport() => _dataReads.DmemrdReport();

        /// <summary>Queued messages a walk reached that were assigned to another CPU and left alone.</summary>
        public long MessagesLeftForAnotherCpu;

        /// <summary>Carries out one message and answers it.</summary>
        /// <param name="msgBase">Emulator BYTE address of the message block.</param>
        /// <returns>true when a message addressed to the ND-500 was executed and answered.</returns>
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
                    understood = ReadProcessMemory(msgBase, micfu);
                    break;
                case N5MicroFunction.DataMemoryWrite:    // 0o11 DMEMWR - WRITE (buffer B -> target A)
                case N5MicroFunction.PhysicalWrite:      // 0o31 PHYSWR - WRITE
                case N5MicroFunction.InstructionMemoryWrite: // 0o35 IMEMWR - WRITE
                    understood = WriteProcessMemory(msgBase, micfu);
                    break;
                case N5MicroFunction.ResidentRead:
                    understood = ReadResident(msgBase);
                    break;
                case N5MicroFunction.ResidentWrite:
                    understood = WriteResident(msgBase);
                    break;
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
                    understood = WriteRegisters(msgBase);
                    break;
                case N5MicroFunction.RegisterRead: // 20B = 3RREG
                    understood = ReadRegisters(msgBase);
                    break;
                case N5MicroFunction.DepositRegister:   // 17B = 3DEPR (write one register)
                case N5MicroFunction.ExamineRegister:   // 16B = 3EXAR (read one register)
                    understood = DepositOrExamineRegister(msgBase, micfu);
                    break;
                case N5MicroFunction.StartProcess:      // 23B - MSG_START
                case N5MicroFunction.TrapContinue:      // 25B - shares MSG_START [V]
                    if (!StartProcess(msgBase, micfu, out understood))
                        return false;
                    break;
                case N5MicroFunction.MonitorCallContinue: // 24B - MSG_CONMC (3MONCO)
                    if (!ContinueAfterMonitorCall(msgBase, micfu, out understood))
                        return false;
                    break;
                case N5MicroFunction.WaitMonitorCall: // 26B - MSG_CONWR (3WMONCO)
                    if (!ContinueWithAnswerData(msgBase, micfu, out understood))
                        return false;
                    break;
                case N5MicroFunction.Mono:
                    // 0o34 is a NAMESPACE COLLISION: the SYMBOL 3MONO=0o34 (ND500; semantics only
                    // partly documented) AND IMEMRD=0o34 in the B30 octobus copy family. On ND-5000
                    // the microcode dispatches 0o34 to the direction-fixed addrB->addrA block copy
                    // (proven byte-exact by the microword CpuND5000UC's IMEMWR-then-IMEMRD round-trip);
                    // on ND500 it stays the answer-only 3MONO. [differential-oracle finding 2026-07-21]
                    if (Generation != Nd500Generation.ND500)
                    {
                        // On B30 0o34 = IMEMRD, a READ (ND-500 side addrA -> buffer addrB).
                        _copier.PerformOctobusBlockCopy(msgBase, writeToNd500: false, ProcessHost);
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
                    _declineFirstReason[micfu] = string.IsNullOrEmpty(_trail.LastDeclineReason)
                        ? "(no reason logged - the refusing arm is silent, itself worth fixing)"
                        : _trail.LastDeclineReason;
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
                            + (string.IsNullOrEmpty(_trail.LastDeclineReason)
                                ? "  (no DECLINED reason was logged - the refusing arm is silent, "
                                  + "which is itself worth fixing)"
                                : "  REASON: " + _trail.LastDeclineReason));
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
            TraceConnectCall(monNumber, argCount, argValues, answerInPlace);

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
            uint msgBase = _processes.ResolveMessageForRunningProcess("mon-stop");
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

            WriteStopRecord(msgBase, savedP, monNumber, argCount);

            LogMonitorCallAnswer(msgBase, monNumber, argCount, argAddresses, argValues);

            WriteCallArguments(msgBase, argCount, argAddresses, argValues);

            LogConnectArguments(msgBase, monNumber, argCount);

            CopyOutputBuffer(msgBase, monNumber, monRole, argCount, argAddresses, argValues);

            CountMonitorCallStop(msgBase, savedP, monNumber, argCount, argValues);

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
                _processes.SetActiveProcessMessage(msgBase, "announce-swapper-alive");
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
            _processes.SetActiveProcessMessage(msgBase, "restart-tail");
            LastProcessedMicroFunction = (N5MicroFunction)micfu;
            LastProcessedMessageAddress = msgBase;
        }

        /// <summary>
        /// T1: answer the running process's activation message with a TRAP stop
        /// record - the microcode's TRAP_GENx -> MSG_END path (pseudocode §3.9,
        /// offset table §3.10):
        ///   STOPR@11B := 2 (TRAPCODE) [V 013513/013571];
        ///   TRAPN@16B := trap number (page fault = 46B) [V TRAP_GEN1C/4C];
        ///   trapping P and restart P into the status-word slots HW 0o12 and
        ///   0o14 (one P twice for a page fault, the TRAP_GEN4B shape [V 013572/013573] - trap stops do NOT write P at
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
            return AnswerTrapStop(trapNumber, trappingPc, trappingPc, trapAddress, mmsStatus: 0, physicalSegment: 0);
        }

        /// <summary>
        /// Full-record variant: callers that know the MMS status word and the
        /// failing physical segment (DMM,CAP low 13 bits) supply them here and
        /// they land in the carved per-trap slots. 0 = slot written as 0.
        /// </summary>
        /// <param name="trapNumber">
        /// Number of the trap.
        /// </param>
        /// <param name="trappingPc">
        /// Address of the instruction that gave the trap, or of the CALL when inside a call.
        /// </param>
        /// <param name="restartPc">
        /// Address where the process goes on: the same for a fault, the next instruction for a trap handled after its instruction.
        /// </param>
        /// <param name="trapAddress">
        /// The address it failed on.
        /// </param>
        /// <param name="mmsStatus">
        /// Status word of the memory management.
        /// </param>
        /// <param name="physicalSegment">
        /// The physical segment.
        /// </param>
        /// <returns>
        /// False when no message of the process is active.
        /// </returns>
        public bool AnswerTrapStop(ushort trapNumber, uint trappingPc, uint restartPc, uint trapAddress, uint mmsStatus, ushort physicalSegment)
        {
            lock (_engineLock) // serialize vs a concurrent ND500 IOX-thread activate (R2)
            {
                return AnswerTrapStopLocked(trapNumber, trappingPc, restartPc, trapAddress, mmsStatus, physicalSegment);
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

        private bool AnswerTrapStopLocked(ushort trapNumber, uint trappingPc, uint restartPc, uint trapAddress, uint mmsStatus, ushort physicalSegment)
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
                msgBase = _processes.ResolveMessageForRunningProcess("trap-stop");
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

            WriteTrapRecordHead(msgBase, trapNumber, trappingPc, restartPc, trapAddress);

            // The trap-dependent area (HW 0o17+) is GENERATION-SPECIFIC - settled
            // 2026-08-11 by carving the ND500 writer at CS 011271-011337 of
            // CONT-STORE-10611 (CARVE-ANSWER-ND500-TRAPWRITER-S2-CONTROL-2026-08-11):
            // the header above is identical on both generations, the fault
            // parameters are not.
            if (Generation == Nd500Generation.ND500)
            {
                if (trapNumber == 0x26)
                {
                    WriteNd500PageFault(msgBase, trappingPc, trapAddress, mmsStatus, physicalSegment);
                }
                else if (trapNumber == 0x24)
                {
                    WriteNd500ProtectViolation(msgBase, trapAddress, mmsStatus);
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
                WriteNd5000PageFault(msgBase, trappingPc, trapAddress, mmsStatus, physicalSegment);
            }
            else
            {
                WriteNd5000TrapDetails(msgBase, mmsStatus, physicalSegment);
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

            // Before the answer, as the microprogram does: SINTRAN may take the message out of the queue after it.
            host.ProcessStopped(((uint)host.ReadNd100Word(msgBase) << 16) | host.ReadNd100Word(msgBase + 2));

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

            _processes.SetActiveProcessMessage(0, "cleared");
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
