//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500.Servicer
{
    // 5MPM mailbox protocol vocabulary, shared by BOTH doorbell generations
    // (ND500 3022/5015 and ND-5000 Octobus/ACCP). Moved verbatim from
    // NDBusND500IF (S0 extraction) — the message format is defined by the
    // ND-500 microcode + SINTRAN, not by any particular bus card.
    // Architecture: ND500-MICROCODE-INTEGRATION-ARCHITECTURE-2026-07-16.md §3.

    /// <summary>
    /// 5MPM mailbox message STATUS word values (message word offset 2, N5STA).
    /// Grade SYMBOL (swapper N500-SYMBOLS + manual ordering agree):
    /// MSGN5=1, WAITI=2, ANSWE=3, 5ERAN=4; 0=free is INFERRED (no symbol).
    /// High bits (160000 octal) carry power-fail flags and are preserved by the driver.
    /// Source: ND500-5MPM-MESSAGE-AND-ACTIVATION.md + ND500-STATUS-AND-INDEX.md sec 2.3.
    /// </summary>
    public enum N5MessageStatus : ushort
    {
        /// <summary>0 - message block free (INFERRED - no symbol)</summary>
        Free = 0,
        /// <summary>1 - MSGN500: message to ND-500</summary>
        ToNd500 = 1,
        /// <summary>2 - WAITING: message in process</summary>
        Waiting = 2,
        /// <summary>3 - ANSWER: answer to ND-100</summary>
        Answer = 3,
        /// <summary>4 - 5ERANSWER: error return from ND-500</summary>
        ErrorAnswer = 4
    }

    /// <summary>
    /// MICFU micro-function codes (message word offset 6) - the command the ND-500
    /// microcode executes. Values are OCTAL in the symbols; stored decimal here.
    /// Grade SYMBOL (L07 tables). Source: ND500-BUS-INTERFACE-REFERENCE.md sec 6.4.
    /// (Renamed from the nested NDBusND500IF.MicroFunction in the S0 extraction —
    /// same values, same docs.)
    /// </summary>
    public enum N5MicroFunction : ushort
    {
        /// <summary>1 - 3RMICV: read microprogram version (the watchdog message, SENDE=-1)</summary>
        ReadMicroVersion = 1,
        /// <summary>5 - 3SWMESS: message to swapper</summary>
        MessageToSwapper = 5,
        /// <summary>
        /// 12B - MSG_CACHE: conditional cache clears; one halfword param whose bits
        /// select CLR_IC / CLR_DC / CLR_DUDC (microcode-VERIFIED, B30 @015640 ->
        /// MSG_CCONMC 016121-016131). Live-traced 2026-07-17: SINTRAN sends this with
        /// param 147717B right after the 44x 14B swapper-image transfer - flush caches
        /// before starting the freshly written code. Rejecting it aborts the swapper
        /// load silently ("Loading Swapper" repeats forever).
        /// </summary>
        CacheControl = 10,
        /// <summary>
        /// 20B - 3RREG: REGISTER READ — the read twin of 21B (layout INFERRED as the
        /// mirror: first register number at word 7, count at 10B, 32-bit ND-100
        /// DESTINATION address at 11B-12B). ND500-only: MSG_ILLEG in both 5800
        /// listings (B30 @015244, A30 @014260).
        /// </summary>
        RegisterRead = 16,

        /// <summary>
        /// 21B - 3WREG: REGISTER WRITE — SINTRAN loads process 0's initial register
        /// context (including P = the swapper's entry point) after placing the
        /// swapper image (LDSWA; Micro Program Guide section 13.13; acceptance
        /// chain in ND500-MAILBOX-MESSAGE-CATALOG.md section 7d). Layout: first
        /// register number at word 7, register count at 10B, 32-bit ND-100 source
        /// address at 11B-12B; the answer carries no data (ANSWER vs 5ERANSWER).
        /// GENERATION-DEPENDENT: in BOTH 5800 listings this is MSG_ILLEG
        /// (B30 @015245, A30 @014261) — an ND500-only code, like 05/27B being
        /// dropped the other way. The register-image width (2 words/register,
        /// high halfword first) is INFERRED, not byte-proven.
        /// </summary>
        RegisterWrite = 17,

        /// <summary>
        /// 22B - MSG_STARTP0: start process 0 (the swapper). Microcode does context
        /// bookkeeping + a soft OCB self-command, then answers (B30 @015660).
        /// </summary>
        StartProcessZero = 18,
        /// <summary>23B - 3START: start process</summary>
        StartProcess = 19,
        /// <summary>24B - 3MONCO: restart after monitor call</summary>
        MonitorCallContinue = 20,
        /// <summary>25B - 3TRACO: trap continue</summary>
        TrapContinue = 21,
        /// <summary>26B - 3WMONCO: wait monitor call</summary>
        WaitMonitorCall = 22,
        /// <summary>27B - 3FITRNSF: file transfer</summary>
        FileTransfer = 23,
        /// <summary>34B - 3MONO (symbol-verified value; semantics partly documented)</summary>
        Mono = 28,
        /// <summary>44B - 3RPREG: read P register (histogram message)</summary>
        ReadPRegister = 36,

        /// <summary>
        /// 13B - MSG_RESIRD: resident/data-memory READ transfer. Microcode-VERIFIED
        /// (lossless B30 listing, MICROCODE-ANSWER-INIT-SAMSON-AND-13B-2026-07-17.md):
        /// a pure block copy - src ND-500 addr at word offsets 7-10B, dest physical
        /// addr at 11B-12B, byte count at 13B; no content generation or validation.
        /// Live-traced 2026-07-16: SINTRAN's post-CS-load read - src=0,
        /// dest word 0x212400, count 4000B=2048 bytes; rejecting its CONTENT produces
        /// "Error when loading Control Store" + "Error in memory configuration".
        /// </summary>
        ResidentRead = 11,

        /// <summary>
        /// 14B - MSG_RESIWR: resident/data-memory WRITE transfer. Microcode-VERIFIED
        /// exact mirror of 13B (same doc): dest ND-500 addr at offsets 7-10B, src
        /// physical addr at 11B-12B, byte count at 13B.
        /// </summary>
        ResidentWrite = 12,

        // ── Physical-window block-copy family (octobus/B30) ──
        // The B30 microcode dispatches DMEMRD/WR, RESIRD/WR, PHYSRD/WR, IMEMRD/WR to the SAME
        // direction-fixed (addrB -> addrA) copy engine over one flat, byte-addressed window; the
        // D-space / I-space / physical / resident distinction is a space-select on real hardware
        // but ALIASES in the flat model (CpuND5000UC IMEMWR-then-IMEMRD round-trips through the same
        // array). Param layout is the calibrated 3-word header: addrA @ msg+14 (SC3, DEST), addrB
        // @ msg+18 (SC7, SOURCE), byte count @ msg+22 (SC4). [V MailboxCopyTests, byte-exact vs B30]

        /// <summary>0o10 (0x08) - DMEMRD: data-memory READ transfer (copy-family, addrB-&gt;addrA).</summary>
        DataMemoryRead = 8,
        /// <summary>0o11 (0x09) - DMEMWR: data-memory WRITE transfer (copy-family, addrB-&gt;addrA).</summary>
        DataMemoryWrite = 9,
        /// <summary>0o30 (0x18) - PHYSRD: physical-memory READ transfer (copy-family, addrB-&gt;addrA).</summary>
        PhysicalRead = 24,
        /// <summary>0o31 (0x19) - PHYSWR: physical-memory WRITE transfer (copy-family, addrB-&gt;addrA).</summary>
        PhysicalWrite = 25,
        /// <summary>
        /// 0o35 (0x1D) - IMEMWR: instruction-memory WRITE transfer (copy-family, addrB-&gt;addrA).
        /// NB the READ twin IMEMRD (0o34/0x1C) COLLIDES with <see cref="Mono"/> (3MONO = 0o34);
        /// resolving that needs the microcode MICFU dispatch, so IMEMRD is deliberately NOT added
        /// here yet.
        /// </summary>
        InstructionMemoryWrite = 29,

        /// <summary>
        /// 16B - 3EXAR: EXAMINE REGISTER - read ONE ND-500 register (the read member of
        /// the register examine/deposit family; twin of 17B DEPOSIT). Symbol 3EXAR=000016
        /// [N500-SYMBOLS.SYMB:3193 L07 / N5000-SYMBOLS.SYMB:3281 M06]. NPL receive dispatch
        /// N5XXC @133512 slot 16 = EXARG, QUEUE-ONLY - falls to the common tail @133626
        /// (set timeout timer + GO FAR TOQUEUE), no ND-100 post-processing
        /// [MP-P2-N500.NPL:395,414-422]. ND500-500 family (generation-dependent, like the
        /// 20B/21B twins that are MSG_ILLEG on the 5800 B30 image). Single-register message
        /// layout is INFERRED (register-family mirror of 20B), not byte-pinned - the exact
        /// fields live in the ND5000UC microcode listing outside this repo.
        /// </summary>
        ExamineRegister = 14,

        /// <summary>
        /// 17B - 3DEPR: DEPOSIT REGISTER - write ONE ND-500 register (the write member of
        /// the register examine/deposit family; twin of 16B EXAMINE). Symbol 3DEPR=000017
        /// [N500-SYMBOLS.SYMB:3192 L07 / N5000-SYMBOLS.SYMB:3282 M06]. NPL receive dispatch
        /// N5XXC @133512 slot 17 = DEPRG, QUEUE-ONLY (common tail @133626, no ND-100 post-
        /// processing, MICFU not rewritten) [MP-P2-N500.NPL:397,414-422]. On the answer
        /// DECOMESS routes non-{3MONCO,3TRACO,3START,3WMONCO} to 5RRTWT (restart the ND-100
        /// requester): the microcode need only set N5STA:=ANSWER(3) vs 5ERANSWER(4) - NO data
        /// read-back on the deposit path (identical rule to the 21B 3WREG twin). D4 boot-
        /// harness trace 2026-07-19: SINTRAN sends 17B right after the 21B register-block
        /// write, and it was the ONLY 5ERANSWER (default case) = the post-CS-load blocker.
        /// See ND500-MAILBOX-MESSAGE-CATALOG.md 7c/7c-bis. ND500-500 family. Single-register
        /// layout INFERRED (register-family mirror of 21B), not byte-pinned.
        /// </summary>
        DepositRegister = 15
    }

    // ============================================================================
    // THE ND-100 / ND-5000 MESSAGE, FIELD BY FIELD: WHO WRITES IT, WHO READS IT, AND
    // WHAT THE VALUES MEAN
    //
    // Sources, and how each line below is marked:
    //   [SYM]  offset or value from the SINTRAN III VSX/500 L07 symbol file
    //          (N500-SYMBOLS). Octal there; octal here where it ends in B.
    //   [NPL]  read in the SINTRAN source, file and octal address given
    //          (CC-P2-N500, MP-P2-N500, RP-P2-N500, 5P-P2-MON60).
    //   [MIC]  read in the microprogram listing MICRO-5800-B30, octal address given.
    //   [MEAS] measured on a running SINTRAN, date given.
    //   [EMU]  a choice this emulator makes; the real machine does something else
    //          or more.
    //
    // 1. WHAT A MESSAGE IS
    //
    // One message block per ND-500 process, 200B words long [SYM 55MES], in the
    // shared memory. SINTRAN fills it in to ask the ND-5000 for something; the
    // microprogram writes the answer into the SAME block. A process has one block
    // for its whole life, so "the message of process 3" is always the same address
    // (MEAS 12-OCT-2026: process 0 the swapper at 0x8D30, process 1 at 0x8E30,
    // 2 at 0x8F30, 3 at 0x9030, 4 at 0x9130 - 0x100 bytes apart).
    //
    // All offsets are WORDS (16 bits) from the message base. Six words lie IN FRONT
    // of the base and have negative offsets.
    //
    // 2. THE WORDS IN FRONT OF THE BASE
    //
    //  -10B,-7  500TU  [SYM 177770B] Double word. CPU time the process has used, in
    //                  20 ms units. SINTRAN's clock routine adds 1 every 20 ms to the
    //                  process named in the mailbox cell X5PRO [NPL MP 500H2].
    //                  The ND-5000 side must never write here. A write of 1 into the
    //                  high word showed as "21 min 50.7 s" in PROCESS-STATUS
    //                  [MEAS 12-OCT-2026].
    //  -6       5CPUN  [SYM 177772B] The number of the CPU the message is ASSIGNED
    //                  to: 1 for station 070B, 2 for 071B, 3, 4. Written by SINTRAN
    //                  when it queues the message [NPL RP 127502, MP 133674]. Read by
    //                  the microprogram before it takes a message: equal to its own
    //                  number (control store cell 025B, SAMSON_CPU) -> take it
    //                  [MIC 015151-015154]. Not equal -> the microprogram looks at
    //                  5MSFL and at the other CPU and may take the message over by
    //                  writing its own number here [MIC 015155-015174].
    //                  [EMU] not equal -> the message is left alone. No take-over.
    //                  [MEAS 12-OCT-2026] 430 messages, every one had 5CPUN 1..4.
    //  -5       5PRIO  [SYM 177773B] Priority. Higher runs first. The swapper is
    //                  given 300 [NPL MP 133671]; a break sets 5BRKPRIOR
    //                  [NPL MP 141660]; the time slicer counts it up and down
    //                  [NPL MP 134213-134220]. SINTRAN keeps each CPU's queue sorted
    //                  on it [NPL CC 022566-022617] and compares it with the priority
    //                  of the executing process to choose between the doorbell and
    //                  kick 1 [NPL MP ACT50, 145451-145520]. The ND-5000 side does not
    //                  use it.
    //  -1       5MSFL  [SYM 177777B] Flag bits, numbered as SINTRAN numbers them
    //                  (bit 0 = least significant; octal bit numbers from [SYM]):
    //                    bit 15B (0x2000) 5IEXQUEUE  the message is in an execution
    //                                     queue. Set by ITO500XQ, cleared by IFM500XQ
    //                                     [NPL CC 022554, 022670].
    //                    bit 14B (0x1000) 5SYSRES    system-reserved process
    //                                     [NPL 5P 030620].
    //                    bit 13B (0x0800) 5CPUBOUND  the process may only run on the
    //                                     CPU in 5CPUN. Without it SINTRAN moves the
    //                                     message to the active CPU with the shortest
    //                                     queue [NPL RP 127411-127450].
    //                    bit 11B (0x0200) 52ESCSET, bit 10B (0x0100) 5IBRK  break /
    //                                     escape handling [NPL 5P 032644, 035165].
    //                    bit 6   (0x0040) 5ITMQUEUE  the message is in the time queue
    //                                     [NPL CC 022710].
    //                  [MEAS 12-OCT-2026] a user process after CHANGE-CPU: 0x6800
    //                  (in queue, CPU bound, and bit 0x4000 whose name is UNKNOWN).
    //                  The swapper: 0x3000 (in queue, system reserved, NOT bound - so
    //                  the swapper moves between CPUs). The watchdog message: 0x3800, which is what
    //                 SINTRAN builds: 5SYSRES + 5CPUBOUND, priority 77776B, one per
    //                 CPU [NPL RP 131507-131526].
    //                  The ND-5000 side only reads this word.
    //
    // 3. THE WORDS FROM THE BASE
    //
    //   0,1     LINK   [SYM 0,1] Double word. The next message in the queue, as a
    //                  byte offset in the shared memory; -1 (0xFFFFFFFF) ends the
    //                  queue. Written by SINTRAN only, under the semaphore X5SEM
    //                  [NPL CC ITO500XQ 022620-022653]. The microprogram follows it
    //                  [MIC MSG_NEXT 017455-017457].
    //   2       N5STA  [SYM 2] Where the message is in its life. Low 13 bits:
    //                    1 MSGN500   for the ND-5000, not taken yet. The ONLY value
    //                                the microprogram takes [MIC MSG_LINK1 015141-44].
    //                    2 WAITING   taken, the process is executing or parked.
    //                    3 ANSWER    answered, for SINTRAN.
    //                    4 5ERANSWER answered with an error.
    //                  Top 3 bits (0xE000) are power-fail flags; whoever writes the
    //                  low bits keeps them. The microprogram's OCB_CLNUP writes 2 back
    //                  to 1 when a kick takes the process off the CPU [MIC 025570].
    //   3       SENDE  [SYM 3] The process that sent it. -1 for SINTRAN's watchdog
    //                  message [NPL RP 131513].
    //   4       5RECE  [SYM 4] The RECEIVER: the ND-500 process number the message is
    //                  for. 0 is the swapper. This is the number the microprogram
    //                  writes to X5PRO when it starts the process [MIC 015207].
    //                  NAMING TRAP: the emulators call this word "X5CPU". X5CPU is a
    //                  different thing - word 4 of the MAILBOX EXTENSION BLOCK, where
    //                  1 means "microprogram active" [SYM X5CPU=4, MPACT=1]. The two
    //                  have the same offset in two different structures. It is a
    //                  process number, never a CPU number; the CPU number is 5CPUN.
    //   5       5CCLR  [SYM 5] The value the CPU's cache-clear counter X5CCL had when
    //                  this process last ran there. SINTRAN subtracts the CPU's
    //                  current X5CCL from it; not zero means the process has to be
    //                  placed again [NPL MP 145347-145357]. NAMING TRAP: the
    //                  emulators call this word "X5ACT". X5ACT is word 5 of the
    //                  extension block, the doorbell. The ND-5000 side does not touch
    //                  the message's word 5.
    //   6       MICFU  [SYM 6] What the ND-5000 is asked to do. The values and their
    //                  routines are listed with the servicer. The ones that put a
    //                  process on the CPU: 22B start process 0, 23B 3START,
    //                  24B 3MONCO (continue after a monitor call), 25B 3TRACO
    //                  (continue after a trap), 26B 3WMONCO. The ones that only move
    //                  data: 1 3RMICV, 10B/11B DMEMRD/DMEMWR (read/write the memory
    //                  of the process named in 5RECE - the microprogram loads that
    //                  process's context first [MIC 015336] but does NOT execute it),
    //                  13B/14B, 30B/31B, 34B/35B.
    //   7,10B   N500A  [SYM 7] ND-500 address of a transfer, double word; in a
    //                  swapper message the two words are SWFUN and SWRST instead.
    //   11B     N100A / STOPR / ACPRO / KFLIP  [SYM 11B, four names] One word, four
    //                  meanings. Going to the ND-5000 in a transfer: ND-100 address.
    //                  Coming back after a stop: the stop reason (1 = monitor call,
    //                  2 = trap). In a continue: the K flag to give the process.
    //   12B     NUMPA  [SYM 12B] Going back: number of parameters of the monitor
    //                  call. In a continue: a mask of which results to write back.
    //   13B     NRBYT / MCNO / FUNCV  [SYM 13B, three names] Transfer: byte count.
    //                  Stop: the monitor call number. Continue: the function value.
    //   14B     MSWMC  [SYM 14B] swapper monitor call field.
    //   16B     TRAPN  [SYM 16B] trap number of a trap stop.
    //   37B     SMCNO  [SYM 37B] SINTRAN's saved copy of MCNO [NPL MP 1302].
    //   147B    PLINK  [SYM 147B] Link to the PREVIOUS message, SINTRAN's own
    //                  [NPL CC 022633-022643]. The ND-5000 side does not use it.
    //
    // 4. THE QUEUES AND THE MAILBOX
    //
    // There is one mailbox header for the machine and one extension block per CPU,
    // 256 bytes apart (extension block of CPU n = header + n * 256).
    //
    // Header [SYM]:   0 X5SEM   the semaphore every queue change is made under.
    //                           SINTRAN takes it with TSET / TSETP [NPL CC SLOCK
    //                           023667], the microprogram with LOCK_QUE [MIC 025442].
    //                 3 X5HEN, 4 X5FYL, 5 X5MXF, 6-7 X5FIF  the ring the answered
    //                           messages are handed back to SINTRAN in.
    //                 47B X5RES who holds X5SEM: -1 is the ND-100 [NPL CC 024003].
    // Extension block [SYM]:
    //                 0-1 X5BEX  head of THIS CPU's execution queue, -1 = empty.
    //                 2-3 X5NAC  the next CPU's extension block.
    //                 4   X5CPU  1 (MPACTIVE) = this CPU's microprogram runs. SINTRAN
    //                           only gives work to a CPU that has 1 here [NPL MP
    //                           145435, RP 127436]. [MEAS 12-OCT-2026] it is 1 without
    //                           the emulator writing it.
    //                 5   X5ACT  the doorbell: SINTRAN writes 0 to say "walk your
    //                           queue" when the CPU is idle [NPL MP ACT51 145500].
    //                 6   X5PRO  the process this CPU executes, -1 idle, written by
    //                           the microprogram [MIC PRNOWR 025416].
    //                 7   X5STA  the CPU's octobus station.
    //                 10B X5CLR, 11B X5CCL  cache-clear request and its counter.
    //
    // Each CPU has a queue of its own (X5BEX), sorted on 5PRIO, and its length is in
    // SINTRAN's own LEXQUEUE. A message is in exactly one queue.
    //
    // 5. THE LIFE OF A MESSAGE, AND WHAT THE EMULATOR MUST HONOUR
    //
    //   a. SINTRAN picks the CPU: the one in 5CPUN if 5CPUBOUND, else the active CPU
    //      with the shortest queue, and writes 5CPUN [NPL RP 127404-127510].
    //   b. Under X5SEM it links the message into that CPU's queue (ITO500XQ) and
    //      sets N5STA = 1.
    //   c. If that CPU is idle (X5PRO = -1) it writes X5ACT = 0. If the CPU executes
    //      a process of lower priority it sends kick 1 [NPL MP ACT50-ACT52].
    //   d. The microprogram, idle or kicked, walks its queue under LOCK_QUE. On a
    //      kick it first takes the executing process off the CPU: saves its
    //      context, writes its message back to N5STA = 1 [MIC ACTIVATE 024723].
    //   e. It takes the first message with N5STA = 1 and its own number in 5CPUN,
    //      writes N5STA = 2 and does what MICFU says. If that starts a process the
    //      walk ENDS there: the microprogram executes the process and is not in its
    //      message loop again until the process stops.
    //   f. At a stop it saves the context, writes the stop record into the message,
    //      N5STA = 3, puts the message in the ring and interrupts the ND-100.
    //
    // What follows from this for an emulator with several CPUs:
    //   - A walk must not take a message whose 5CPUN is another CPU's. A walk can
    //     REACH such a message, because SINTRAN relinks the queues while a CPU
    //     walks and this emulator does not hold X5SEM for the whole walk.
    //   - A walk must stop when one of its messages has started a process.
    //   - A process is not tied to a CPU. The swapper is not CPU bound, so its
    //     message can go to another CPU's queue between two stops. Everything a
    //     process needs to continue must therefore be where every CPU finds it:
    //     the context block in the shared memory, and what the block does not
    //     carry in one table for all CPUs. A CPU that still holds an old copy of a
    //     process must notice that another CPU has executed it since, and reload.
    //   - DMEMRD and DMEMWR load the named process's context so that its addresses
    //     translate. That must not release the process to execute.
    // ============================================================================

    /// <summary>
    /// 5MPM mailbox message WORD offsets (octal in the symbols, decimal constants here).
    /// Grade SYMBOL (swapper N500-SYMBOLS.SYMB). Offsets 11B/13B are direction-dependent
    /// overlays (STOPR/N100A/ACPRO and MCNO/NRBYT respectively).
    /// Source: ND500-5MPM-MESSAGE-AND-ACTIVATION.md.
    /// </summary>
    public static class N5MessageOffsets
    {
        public const int N5STA = 2;   // message status word (N5MessageStatus)
        public const int SENDE = 3;   // sender (watchdog = -1)
        public const int X5CPU = 4;   // 5RECE: the receiver PROCESS number (0 = swapper). Misnamed - see section 3 above
        public const int X5ACT = 5;   // 5CCLR: the CPU's X5CCL when the process last ran. Misnamed - see section 3 above
        public const int MICFU = 6;   // micro-function (N5MicroFunction)
        public const int N500A = 7;   // ND-500 logical address - HIGH halfword of a 32-bit
                                      // word spanning offsets 7-10B (microcode-verified:
                                      // MSG_RESIRD/RESIWR read the full word HW 7-8; the
                                      // same slot doubles as saved-P on MON/trap stops.
                                      // Source: MICROCODE-ANSWER-INIT-SAMSON-AND-13B-2026-07-17.md)
        // WARNING - THE NAME IS THE WRONG ARM OF AN OVERLAY, and it cost a full day
        // on 2026-08-25. Offset 10B is NOT the low half of the 7-10B address word.
        // The byte-verified SWMSG field dossier (NDInsight
        // SINTRAN/ND500/N5SWAP-SWMSG-FIELD-DOSSIER-RELAY-2026-08-17.md) grades it
        // PROVEN as its OWN field:
        //     7   = SWFUN / N500A  (overlay: MSW* code if MICFU=3SWMESS, else ND-500 addr)
        //     10B = SWRST          (swap restart status)  [L07:3481; MP:500]
        // Reading 7-10B as one 32-bit address is only correct for the RESIRD/RESIWR
        // block-copy arm. On a swapper page-fault request the REAL swapper reads 10B
        // as a SEGMENT NUMBER and range-checks it against [7, bound] - measured at
        // pseg $1000053747, which loads error 0o2067 and returns with K set when it
        // fails. That is the live cpu-stat page-in failure. WHO fills 10B for that
        // direction is still [OPEN]: the ND500 trap writer does not (its MAR starts
        // at 0o11 - AM#12 is message base+2, pinned at CS 007622-007624, so 011271's
        // AM#12+7 lands on STOPR), and neither does AnswerTrapStop.
        public const int N500A_LO = 8; // 10B: SWRST in the swapper direction - see above
        public const int STOPR = 9;   // 11B: stop reason / N100A / ACPRO (direction-dependent)
        public const int NUMPA = 10;  // 12B: number of parameters
        public const int MCNO = 11;   // 13B: mon-call number / NRBYT byte count (direction-dependent)
        public const int MSWMC = 12;  // 14B: swapper mon-call field
        public const int TRAPN = 14;  // 16B: trap number
        public const int SMCNO = 31;  // 37B: saved mon-call number

        // --- SWMSG swapper fields -------------------------------------------------------
        // The swapper's own work message re-uses the SAME mailbox block (it carries MICFU
        // like any other), with the swapper protocol living further up. SINTRAN's
        // SWPDECODER is a GOSW on SWPFU, so SWPFU - NOT the by-reference MON arguments -
        // is the field an "illegal monitor call number" (1013B) is judged against. The four
        // argument cells we were logging are a DIFFERENT namespace (the swapper's own
        // 0..34B dispatch at DSEG 0x240B0); do not check one against the other's bound.
        // Symbol pins [V]: SWPFU=000101, SWPST=000103, HSWPI=000104 (SWMSG.SWPINFO)
        //   - NDInsight/SINTRAN/ND500/CARVE-RUN-TO-WORK-POSTING-CHAIN-2026-07-20.md:130
        public const int SWPFU = 65;   // 101B: swapper function code (SWPDECODER's GOSW index)
        public const int SWPST = 67;   // 103B: swapper status
        public const int SWPINFO = 68; // 104B: HSWPI - swapper info pointer
    }
}
