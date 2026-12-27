//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500.Servicer
{
    /// <summary>
    /// The page fault a DMEMRD (10B) or DMEMWR (11B) ran into, as the host's MMU walk
    /// recorded it. Filled by <see cref="INd500ProcessHost.TryFindDataFault"/>.
    /// Same fields as nd500x's NdbusDataFault (ndbus_servicer.h, commit fb39715).
    /// </summary>
    public readonly struct Nd500DataFault
    {
        /// <summary>Creates a fault record.</summary>
        public Nd500DataFault(uint logicalAddress, uint mmsStatus, ushort physicalSegment)
        {
            LogicalAddress = logicalAddress;
            MmsStatus = mmsStatus;
            PhysicalSegment = physicalSegment;
        }

        /// <summary>The first byte whose page is not there.</summary>
        public uint LogicalAddress { get; }

        /// <summary>Memory-management status word, in the trap-stop form (bits 31-29 = 100 read / 101 write, low byte the MMWHERE code).</summary>
        public uint MmsStatus { get; }

        /// <summary>The physical segment the walk used.</summary>
        public ushort PhysicalSegment { get; }
    }

    /// <summary>
    /// The servicer-to-CPU direction of the R1/M1 integration: whoever runs the
    /// real ND-500 process (the CpuND500 bridge) implements this and registers
    /// on the servicer (ProcessHost property).
    ///
    /// ANSWER-AT-STOP SEMANTICS [V microcode MSG_START -> CNTXTLOAD -> EXECUTE;
    /// catalog answer-in-place model]: a start-class MICFU (3START/3TRACO/22B)
    /// does NOT answer its message immediately - the message stays WAITING(2)
    /// while the process runs, and the process's NEXT STOP (MON call, trap,
    /// completion) answers the process's OWN activation message. The pre-CPU
    /// servicer answered immediately as a placeholder; when a ProcessHost takes
    /// the start, that placeholder is bypassed.
    ///
    /// THREADING: called on the servicer's (CPU's) thread, synchronously from
    /// ProcessMessage. The implementation typically loads the context and wakes
    /// the run thread; it must not run instructions inline here.
    /// </summary>
    public interface INd500ProcessHost
    {
        /// <summary>
        /// Kick 1 or 2 arrived from the ND-100. If the CPU is executing a process, that process
        /// must come off the CPU before the queue is walked (the microprogram's ACTIVATE,
        /// 024723: CNTXTSAVE, OCB_CLNUP, then the walk). Called on the frame-delivery thread;
        /// the host must only ask, the CPU's own thread does the work.
        /// </summary>
        void OnPreemptKick() { }

        /// <summary>
        /// Asked by the queue walk before it serves each message. True means the CPU has
        /// begun to execute a process - an earlier message in this same walk started it - and
        /// the walk must end here, leaving this message and the ones behind it in the queue.
        /// </summary>
        /// <remarks>
        /// The microprogram takes one message at a time (ND-05.017.01 Appendix A.7): once a
        /// message has started a process it executes that process and is not in its message
        /// loop at all. The messages left behind are served when the process stops, or when
        /// SINTRAN sends the kick that takes it off the CPU. A host that answers true must
        /// arrange for the queue to be walked again when its CPU parks.
        /// </remarks>
        bool WalkMustStopCpuIsExecuting() => false;

        /// <summary>
        /// A start-class message arrived (MICFU 22B/23B/25B - StartProcessZero,
        /// StartProcess, TrapContinue; 23B and 25B share MSG_START [V]).
        /// </summary>
        /// <param name="msgByteAddress">The activation message - becomes the process's
        /// answer-in-place message; the implementation must remember it for the stop.</param>
        /// <param name="micfu">The raw MICFU code.</param>
        /// <returns>
        /// true  = process taken: the servicer leaves the message WAITING and
        ///         does NOT answer - the stop will (AnswerProcessStop).
        /// false = not taken (no CPU / not runnable): the servicer answers
        ///         immediately, exactly the pre-CPU placeholder behavior.
        /// </returns>
        bool OnStartProcess(uint msgByteAddress, ushort micfu);

        /// <summary>
        /// R2b: the SAMSON (ND-5000) variant of the start - on that generation
        /// there is NO 21B register image (MSG_ILLEG); the context comes from
        /// the per-process CONTEXT BLOCK the microcode's NEWCNTXT loads
        /// (CNTXT-BLOCK-DECODE-2026-07-17.md). The servicer computes the block
        /// address (0o4000 + 0o400*(X5CPU+1), ND-500 physical bytes [V]) and
        /// passes it here. Same taken/declined semantics as OnStartProcess.
        /// Default false so start-only ND500 hosts keep compiling.
        /// </summary>
        bool OnStartProcessND5000(uint msgByteAddress, ushort micfu, uint ctxNd500ByteAddress) => false;

        /// <summary>
        /// Read raw bytes of ND-500 DATA memory at a LOGICAL address, for the inline user-buffer
        /// copy the microcode performs on the output monitor calls.
        ///
        /// WHY THIS IS NEEDED. MP-P2-N500.NPL:140656 gives SINTRAN two legal ways to obtain a
        /// monitor call's user buffer, chosen by MIFLAG bit WSMC: either it issues 3RMED (MICFU
        /// 10B) and we fetch, or the buffer already sits inline in the message at ABUFA and it
        /// just reads it. MEASURED on the ND500 lane (whole-run MICFU tally, not a ring):
        /// 3RMED is NEVER sent - 12B:1 13B:8 14B:44 17B:8 20B:2 21B:2 23B:3 24B:218 25B:142
        /// 26B:1 30B:2 31B:3, no 10B at all. So SINTRAN takes the inline arm, and on this lane
        /// OUR engine plays the microcode's role, which makes filling ABUFA our obligation.
        ///
        /// The address is LOGICAL and needs the MMU, which only the CPU-backed host has - hence
        /// this hook rather than a servicer-side read. Default false so hosts without a CPU
        /// simply decline and the servicer leaves the buffer alone.
        /// </summary>
        /// <param name="logicalAddress">ND-500 data-space logical address of the first byte.</param>
        /// <param name="destination">Buffer to fill; must hold at least <paramref name="count"/> bytes.</param>
        /// <param name="count">Number of bytes to read.</param>
        /// <returns>True if every byte translated and was read.</returns>
        bool TryReadDataBytes(uint logicalAddress, byte[] destination, int count) => false;

        /// <summary>
        /// Resolves a physical segment number plus an offset inside it to an ND-500 physical byte
        /// address, using the attached CPU's own physical segment table walk.
        /// </summary>
        /// <param name="physicalSegment">Physical segment number from a message MSWMC field.</param>
        /// <param name="offsetInSegment">Byte offset inside that segment.</param>
        /// <param name="nd500PhysicalByteAddress">Resolved ND-500 physical byte address.</param>
        /// <returns>
        /// False when no CPU is attached, there is no physical segment table, or the entry is zero -
        /// in which case the caller must NOT silently fall back to treating the offset as a physical
        /// address. That fallback is what standoff 269 diagnosed.
        /// </returns>
        bool TryResolvePhysicalSegment(uint physicalSegment, uint offsetInSegment,
            out uint nd500PhysicalByteAddress)
        {
            nd500PhysicalByteAddress = 0;
            return false;
        }

        /// <summary>
        /// Write ND-500 DATA memory through the MMU, in the running process context.
        /// The mirror of TryReadDataBytes, needed to service ND500 DMEMWR (0o11 / 3WMED):
        /// SINTRAN posts a com-buffer and expects the bytes placed at an ND-500 LOGICAL address.
        /// Default false so a host that cannot do it declines rather than silently no-ops.
        /// </summary>
        bool TryWriteDataBytes(uint logicalAddress, byte[] source, int count) => false;

        /// <summary>
        /// After a DMEMRD (10B, SINTRAN 3RMED) or DMEMWR (11B, 3WMED) whose read or write
        /// failed: walk the same bytes through the loaded process's data MMU, as the transfer
        /// does, and report the first PAGE FAULT (trap 46B) the walk meets.
        /// </summary>
        /// <remarks>
        /// WHY: SINTRAN treats a page fault in these two transfers as an ordinary page fault.
        /// DECOERRMESS (MP-P2-N500.NPL 135240-135273) takes an error answer (N5STA = 4) whose
        /// TRAPN is 46B and whose MICFU is 3RMED or 3WMED to ITRAPDECODER, which tags the
        /// message and starts the swapper (135336-135367); after the swapper's OK, SWPDECODER
        /// sends the same message again (135654-135670). So the answer must carry the fault for
        /// the swapper to bring the page in. Without it TRAPN still holds an older stop's 46B,
        /// the swapper is asked for a page that is already there, and the same request comes
        /// back for ever (COBOL-85 K01's first MON 162B, nd-lang BUGS.md P15; nd500x fb39715).
        ///
        /// The walk must not raise a trap and must leave the named process parked exactly as
        /// it was. Only a page fault is reported: a protect violation or any other refusal
        /// returns false, and the servicer then declines the transfer as before.
        ///
        /// Default false: a host that cannot walk declines as before.
        /// </remarks>
        /// <param name="logicalAddress">ND-500 logical data address of the first byte of the transfer.</param>
        /// <param name="count">How many bytes the transfer has.</param>
        /// <param name="isWrite">True for DMEMWR, false for DMEMRD.</param>
        /// <param name="fault">Filled when the walk found a page fault.</param>
        /// <returns>True when a page fault was found and <paramref name="fault"/> is filled.</returns>
        bool TryFindDataFault(uint logicalAddress, int count, bool isWrite, out Nd500DataFault fault)
        {
            fault = default;
            return false;
        }

        /// <summary>
        /// NEWCNTXT for a message that is not a restart: bring the process NAMED by the message
        /// into the CPU before the message touches process memory or registers.
        /// </summary>
        /// <remarks>
        /// The microcode's MSG_DMEMRD (015336) calls NEWCNTXT() before it resolves the address
        /// [V, message-processing reference, MICFU table row 0o10], so a 3RMED/3WMED acts on
        /// the process the message names, not on whichever one is loaded. TryReadDataBytes and
        /// TryWriteDataBytes translate through the LOADED process; with two users running the
        /// same program the logical addresses are identical, so without this a copy for user 1
        /// lands in user 2's page and nothing reports an error.
        /// Message word 4 (SINTRAN's 5RECE, the receiver process number) is what the servicer
        /// calls X5CPU.
        /// </remarks>
        /// <param name="processNumber">Message word 4.</param>
        /// <returns>
        /// True when that process is loaded on return, or when the host has no notion of a
        /// loaded process (the default). False when it could not be brought in.
        /// </returns>
        bool TryLoadNamedProcess(ushort processNumber) => true;

        /// <summary>
        /// True when <paramref name="processNumber"/> is the process whose registers are live in
        /// the CPU. 3DEPR/3RREG use it: the live register file belongs to ONE process, and a
        /// deposit naming another must reach only that one's register block.
        /// </summary>
        bool IsLoadedProcess(ushort processNumber) => true;

        /// <summary>
        /// 17B (3DEPR): deposit ONE register into the process's live register file.
        /// </summary>
        /// <param name="regNum">0-based ND-500 register-block index (0 = P), from message word 7.</param>
        /// <param name="value">32-bit value, from message words 8/9 (high halfword first).</param>
        /// <returns>
        /// <c>true</c> when the deposit was applied. <c>false</c> = no CPU attached, in which
        /// case the servicer answers the message but the value goes nowhere.
        /// </returns>
        /// <remarks>
        /// SINTRAN sends three of these immediately before the 21B image and the 23B swapper
        /// start (P := 0x08000004, ST1 := 2, MTE1 := 0x08000000 on a live SINTRAN III L trace).
        /// They used to be ACKed and discarded because the field layout was unverified; the
        /// layout is now corroborated by register 0 landing exactly on the swapper entry point.
        /// </remarks>
        bool OnDepositRegister(int regNum, uint value) => false;

        /// <summary>
        /// 20B (3RREG): read ONE register from the process's LIVE register file by its 0-based
        /// register-block index (the read twin of <see cref="OnDepositRegister"/>/17B). Task #14.
        /// </summary>
        /// <param name="regNum">0-based register-block index (0 = P), from the read request.</param>
        /// <param name="value">The register's current 32-bit value on success; 0 otherwise.</param>
        /// <returns>
        /// <c>true</c> when a live CPU answered. <c>false</c> = no CPU attached, so the servicer
        /// falls back to the stashed 21B image (the pre-CPU behaviour). Default false so start-only
        /// hosts keep compiling.
        /// </returns>
        bool OnExamineRegister(int regNum, out uint value) { value = 0; return false; }

        /// <summary>
        /// M2: a 24B 3MONCO (MSG_CONMC) restart-after-MON-call arrived. The
        /// implementation applies the ND-100's write-back to the parked process
        /// and resumes it:
        ///   funcv -> X1/I1 (the MON result [V 015721 D,X1]),
        ///   kFlag -> the K flag (the CALLG error convention [V 015727/015731]),
        ///   each (address, value) pair -> a 32-bit write into PROCESS memory
        ///   (the MSG_CONMC_33/4/5 write-back loop [V 015734-015751]; the arrays
        ///   are already mask-filtered by the servicer - NUMPA bit k => param k).
        /// Default false so existing hosts (start-only) keep compiling; a false
        /// return falls back to the pre-CPU immediate answer.
        /// </summary>
        /// <param name="msgByteAddress">The restart message - becomes the process's
        /// NEW answer-in-place message (the microcode re-enters EXECUTE).</param>
        /// <param name="funcv">FUNCV, the 32-bit MON result (message HW 0o13-0o14).</param>
        /// <param name="kFlag">KFLIP != 0 (message HW 0o11): error flag for the K bit.</param>
        /// <param name="writeBackAddresses">Process-memory addresses to write (mask-selected).</param>
        /// <param name="writeBackValues">The 32-bit values for those addresses.</param>
        /// <returns>true = restart taken: message stays unanswered (answer at the
        /// next stop); false = not taken: immediate placeholder answer.</returns>
        bool OnMonitorCallRestart(uint msgByteAddress, uint funcv, bool kFlag,
            uint[] writeBackAddresses, uint[] writeBackValues) => false;

        /// <summary>
        /// The 26B 3WMONCO (MSG_CONWR) variant: exactly OnMonitorCallRestart
        /// PLUS a bounded block copy of answer data into process memory before
        /// the resume [V bus-session decode 015752-016004]. copyData is null
        /// when there is nothing to copy (count 0, or the >=0x2000 oversize
        /// guard fired - in which case funcv/kFlag already carry the forced
        /// X1=0o174 / K=1 result). Default false = pre-CPU immediate answer.
        /// </summary>
        bool OnWaitMonitorCallRestart(uint msgByteAddress, uint funcv, bool kFlag,
            uint[] writeBackAddresses, uint[] writeBackValues,
            uint copyDestAddress, byte[] copyData) => false;
    }
}
