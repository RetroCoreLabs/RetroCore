//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define DEBUG_DETAIL

using System;
using System.Collections.Generic;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// The ND-5000 (SAMSON) side of the octobus: the Access Module (ACCP baby card,
    /// part no. 324702 / print 5602, later 324716 / print 5616) plus the AIB/AOB
    /// buffers that sit on the ND-5000 mother board.
    ///
    /// Primary reference: ND-05.020.01 EN "ND-5000 Hardware Description",
    /// chapter 5 (The Access Module) and Appendix 2 (Octobus Protocol Version 5).
    ///
    /// Real hardware structure (chapter 5):
    /// - The ACCP is an MC68000 running firmware from 128K EPROM. It bridges the
    ///   octobus (via the OCTC gate array + 16x16 FIFO) to the ND-5000 microprogram.
    /// - AOB (Access module Output Buffer): ACCP -> microprogram. When the ACCP
    ///   writes AOB it sets AOBF, and optionally ATRAP (+ OMESS for octobus traffic).
    ///   AOBF and ATRAP are automatically reset when the microprogram reads AOB.
    /// - AIB (Access module Input Buffer): microprogram -> ACCP. Writing AIB sets
    ///   AIBF; the ACCP resets AIBF (RAIBF) after reading.
    /// - When kicks are enabled and ACCPTRAP is NOT set, everything the microprogram
    ///   writes to AIB is sent DIRECTLY to the octobus with no protocol handling by
    ///   the ACCP (chapter 5.3.1). With ACCPTRAP set, the AIB word is an ACCP
    ///   command (chapter 5.3.7, commands 1-3).
    /// - Octobus kicks, idents and multibyte messages to OMD > 3 are written
    ///   directly to the microprogram via AOB with ATRAP + OMESS set. Multibyte
    ///   messages to OMD 0/3 are consumed by the ACCP itself (test programs /
    ///   ACCP library).
    /// - Emergency messages: 241B = master clear (resets ACCP and ND-5000 CPU),
    ///   244B = terminate ACCP (forces the ACCP program into its idle loop).
    ///   (Chapter 5.3.9 "ACCP Timeout" and Appendix 2 section 2.6.)
    ///
    /// Microcode counterpart (verified from MICRO-5800-B30 disassembly):
    /// - ACCP_READ  (CS 016371): spins on AFLAG bit 9, then reads A,SPEC,AOB
    /// - ACCP_WRITE (CS 016402): spins until AFLAG bit 10 clears, writes D,SPEC,AIB
    /// - TRAP_OMESS (CS 016412): octobus message trap handler, calls ACCP_READ
    /// The AFLAG bit meanings (bit 9 = "AOB has data", bit 10 = "AIB still full")
    /// are INFERRED from the loop polarity in the microcode - they are not
    /// documented anywhere we have found. MicroReadAFlags() reproduces that
    /// inferred layout.
    ///
    /// CPU hookup mirrors NDBusND500IF.AttachCpu: the attached IND500Cpu's
    /// TagWritten event is used as the CPU -> interface signal path. For the
    /// octobus generation there is no TAG register; by EMULATOR CONVENTION the
    /// event payload is the 16-bit word the microcode writes to AIB (D,SPEC,AIB).
    /// </summary>
    public partial class OctobusND5000Station : OctobusStationBase, IServicerHost
    {
        #region Constants

        /// <summary>
        /// Default station number: 70 octal = 56 decimal.
        /// ND-5000 CPUs occupy stations 70-76 octal (56-62 decimal) per the
        /// station table in ND-05.020.01 page 329.
        /// </summary>
        public const byte DefaultStationNumber = 56;

        /// <summary>Emergency code 241 octal (EBIT|CMMAC): master clear (reset) the ACCP and ND-5000 CPU.</summary>
        public const byte EmergencyMasterClear = 0xA1;

        /// <summary>Emergency code 242 octal (EBIT|CMACO): continue the ACCP after master clear (PH-P2-OPPSTART.NPL:3932).</summary>
        public const byte EmergencyContinueAccp = 0xA2;

        /// <summary>Emergency code 244 octal: terminate the ACCP (force idle loop).</summary>
        public const byte EmergencyTerminateAccp = 0xA4;

        /// <summary>
        /// ACCP commands the microprogram can issue by setting ACCPTRAP and loading
        /// a command into AIB (ND-05.020.01 chapter 5.3.7).
        /// </summary>
        public enum AccpMicroCommand : ushort
        {
            /// <summary>Command 1: get system parameters (three 16-bit transfers via AOB).</summary>
            GetSystemParameters = 1,

            /// <summary>Command 2: get ASTS + BADAP status (two 16-bit transfers via AOB).</summary>
            GetStatus = 2,

            /// <summary>Command 3: get CPU type (bits 6-4) and model (bits 3-0).</summary>
            GetCpuTypeAndModel = 3
        }

        #endregion

        #region State

        // ---- AOB path (ACCP -> microprogram) ----
        // The hardware has a single AOB register; the ACCP firmware queues messages
        // in RAM until the microprogram consumes the current one. The queue below
        // models that firmware-side buffering.
        private readonly Queue<AobEntry> _aobQueue = new Queue<AobEntry>();

        // The attached microcode CPU's access-module register file, or null when no
        // CpuND5000UC is attached (the functional / test paths).
        //
        // WHY THIS EXISTS: AOB, AIB, AOBF, AIBF and ATRAP are ONE set of hardware
        // flip-flops. The ACCP writes them, the microprogram reads them. Modelling
        // them twice - once here as _aob/_aobf/... and once in AccessModule - means
        // two models of the same register that can disagree, and the microcode only
        // ever sees AccessModule's copy. So when a microcode CPU is attached this
        // station DRIVES AccessModule rather than keeping a private truth: the
        // fields below become a mirror, and AccessModule is the register file.
        //
        // The AFLAG consequence is the reason this matters: the station's own
        // MicroReadAFlags only ever composed bits 9 and 10, so the four dispatch
        // bits SCAN_ACCP tests (5, 6, 11, 12) could never fire. AccessModule
        // composes all six, plus ATRAP at bit 5.
        private RetroCore.CPU.Microcode.ND5000UC.AccessModule _access;

        private ushort _aob;
        private bool _aobf;       // AOB full flag (auto-cleared when microprogram reads AOB)
        private bool _atrap;      // trap signal to the ND-5000 (auto-cleared on AOB read)
        private bool _omess;      // set together with ATRAP for octobus traffic (vs ACCP-originated traps)

        // ---- AIB path (microprogram -> ACCP) ----
        private ushort _aib;
        private bool _aibf;       // AIB full flag (cleared when the ACCP has consumed the word)
        private bool _accpTrap;   // ACCPTRAP bit in the modus register (set by microprogram)

        // ---- ACCP firmware state ----
        private bool _kicksEnabled;   // ENABLE KICKS command state (chapter 5.3 "Enable kicks")
        private bool _accpIdle;       // true after emergency 244B (terminate -> idle loop)

        // Multibyte message collection for OMD 0/3 (consumed by the ACCP itself).
        // SOMB/EOMB reassembly is the shared OctobusMultibyteCollector; it also
        // carries the sender station (see _accpMessage.Source) that replies go to.
        private readonly OctobusMultibyteCollector _accpMessage = new OctobusMultibyteCollector();
        private byte[]? _lastAccpMessage;

        // (The station that sent the SOMB of the message being collected - the
        // reply target - is _accpMessage.Source on the shared collector above.)

        /// <summary>
        /// DIAGNOSTIC ONLY. When true, starting the microprogram (STAMIC0/CONTMIC/RESTMIC) does
        /// NOT clear <c>_accpIdle</c> - i.e. it puts the G10 defect back, so every kick after a
        /// 244B TERMINATE is dropped again for the rest of the run. Used to produce the 244B
        /// TERMINATE snapshot the ACCP team asked for, which the FIXED build cannot produce
        /// because a fixed run never sends 244B. Default false; never set in a normal run.
        /// See E:\Dev\Ronny\NDInsight\SINTRAN\ND5000\OCTOBUS-KICK-AND-MAILBOX-GAP-REGISTER-2026-07-30.md (G10).
        /// </summary>
        public bool Diag_SuppressAccpIdleClearOnMicroStart;

        // ALIVE flip-flop: set iff the ND-5000 microprogram is executing. STARTMIC/
        // CONTMIC/RESTMIC set it; TERMINATE(244B)/STOPMIC/CPURES/master-clear/reset clear
        // it; CMALI(037B) reports it (Messack=running, Messnak-7=not running).
        private bool _microprogramRunning;

        // The microword-CPU run-thread handle (null on the functional CpuND500 path). Held so the
        // STOPMIC/STARTMIC arms can PARK/WAKE the tick loop in lockstep with _microprogramRunning:
        // on real HW the ND-5000 microcode does NOT execute until STARTMIC, and SINTRAN's bring-up
        // is STOPMIC -> DMA the control store (CMWWC) -> STARTMIC. If the tick loop free-runs during
        // that window it executes microcode WHILE ServiceControlStoreWrite() DMAs new microwords
        // into the very store it fetches from -> "Error when loading Control Store" + ND-500 timeout.
        // (Set in AttachMicrocodeCpu; see WakeMicrocodeAdapterIfRunning.)
        private RetroCore.CPU.ND500.CpuND5000Adapter? _microcodeAdapter;

        // The MON-call bridge for the microword CPU. ServiceMicrocodeOnClock reads its RestartPending
        // flag to un-park the CPU after the servicer has applied a MON answer (see that method).
        // (Set in AttachMicrocodeCpu.)
        private RetroCore.CPU.ND500.Servicer.Nd5000CpuProcessBridge? _microcodeBridge;

        // ---- Attached CPU ----
        // (The octobus fabric reference lives in OctobusStationBase.Fabric.)
        private IND500Cpu? _cpu;

        /// <summary>One queued AOB word with its associated flag states.</summary>
        private struct AobEntry
        {
            public ushort Value;
            public bool Atrap;
            public bool Omess;
        }

        /// <summary>
        /// Device-level trace log (enable with DEBUGTRACE 2 &lt;dest&gt;).
        /// Values are logged in octal (Num2Str) to match the ND documentation.
        /// </summary>
        private void Log(string message)
        {
            Logger.Log($"OctobusND5000[st {Numeric.Num2Str(StationNumber)}]: {message}", Logger.LogLevel.Device);
        }

        #endregion

        #region Events and Properties

        /// <summary>
        /// Raised when a kick message arrives for this CPU. Parameter = kick number
        /// (bits 5-0 of the frame). Documented kick numbers (ND-05.020.01 page 336):
        /// 1-2 = activate ND-5000 process, 3 = clear flag/continue, 4 = update
        /// internal clock, 5 = NUCLEUS kick, 6 = save context / go IDLE.
        /// </summary>
        public event Action<int>? KickReceived;

        /// <summary>
        /// Diagnostic tally of every kick frame this station has decoded, indexed by kick
        /// number (0-63), plus <see cref="KicksDroppedDisabled"/> for frames arriving while
        /// kicks are not enabled. A test-visible OBSERVABLE: the station's own Log() output
        /// does not reach a test's TestContext, so "I saw no log line" is NOT evidence that a
        /// kick never arrived. Added 2026-07-30 while diagnosing why the CLRKICK handler did
        /// not appear to fire on the live harness.
        /// </summary>
        public readonly int[] KickCounts = new int[64];

        /// <summary>Kick frames discarded because ENABLE KICKS had not been issued.</summary>
        public int KicksDroppedDisabled;

        /// <summary>
        /// Kick frames counted and handed to <see cref="KickReceived"/> but NOT queued into AOB
        /// because the microword CPU was parked by the C# MON seam at the time (see the kick
        /// delivery in HandleFrame). Real hardware never parks, so a parked CPU's kick backlog is a
        /// host artifact; run666 (2026-09-08) delivered 77 of them as one burst at an unpark.
        /// </summary>
        public int KicksNotQueuedWhileParked;

        /// <summary>
        /// Rolling record of the ACCP (OMD 3) commands this station has been given, and whether
        /// each one produced a reply. Newest last, bounded.
        /// </summary>
        /// <remarks>
        /// GAP G10. SINTRAN sends emergency 244B TERMINATE ACCP on ACCP TIMEOUT
        /// (ND-05.020.01 ch. 5.3.9). Once it does, the microprogram is stopped and every later
        /// kick is correctly ignored - which is why `stop-system` reaches ERRFATAL no matter how
        /// correct the kick-3 handler is. So the real question is WHICH exchange went unanswered,
        /// and this is the instrument that answers it.
        ///
        /// A test-visible field rather than Log() output on purpose: the station's Log() never
        /// reaches a test's TestContext, so "I saw no log line" is not evidence.
        /// </remarks>
        public readonly System.Collections.Generic.List<string> AccpCommandLog =
            new System.Collections.Generic.List<string>();

        /// <summary>
        /// Snapshot of <see cref="AccpCommandLog"/> taken the moment emergency 244B arrived, plus
        /// the count of commands that had gone unanswered by then. Empty if 244B never arrived -
        /// which is the goal state.
        /// </summary>
        public string AccpLogAt244B = "";

        /// <summary>Replies this station has sent on the ACCP command channel.</summary>
        private int _accpReplyCount;

        /// <summary>Commands recorded so far that produced no reply.</summary>
        public int AccpUnansweredCount;

        private void NoteAccpReply() { _accpReplyCount++; }

        /// <summary>Raised whenever a word is loaded into AOB (microprogram should read it).</summary>
        public event Action? AobLoaded;

        /// <summary>Raised when an emergency master clear (241B) resets the CPU.</summary>
        public event Action? MasterCleared;

        /// <summary>AOB full flag (AOBF). True while a word is waiting for the microprogram.</summary>
        public bool Aobf => _aobf;

        /// <summary>ATRAP: trap signal to the ND-5000, set for asynchronous ACCP -> microprogram messages.</summary>
        public bool Atrap => _atrap;

        /// <summary>OMESS: set together with ATRAP when the AOB word came from the octobus (kick etc.).</summary>
        public bool Omess => _omess;

        /// <summary>AIB full flag (AIBF). True while the ACCP has not yet consumed the AIB word.</summary>
        public bool Aibf => _aibf;

        /// <summary>True after emergency 244B: the ACCP firmware sits in its idle loop.</summary>
        public bool AccpIdle => _accpIdle;

        /// <summary>
        /// ON by default (see the note at the initialiser). When true the emulated ACCP answers with the byte
        /// shapes the REAL ND-324716 firmware was measured to send (2026-09-18,
        /// AccpNd500MonStartupHandshakeTests): ack = 1 byte <c>00</c>; nak = 4 bytes
        /// <c>FF, error, 10, 11</c>; RTEST = ack + 16-bit status. Config key
        /// <c>accp_real_reply_shape</c> (<c>off</c> brings the old 2-byte ack / 3-byte nak back).
        /// Not an environment variable: settings are Config keys.
        /// </summary>
        // DEFAULT ON since 2026-09-18: two full-ladder runs with the real shapes (one with the
        // state guards as well) loaded the control store and the swapper and ran a domain to
        // MON 0B.
        public bool RealFirmwareReplyShape { get; set; } = true;

        /// <summary>
        /// When true (the default) every ACCP command passes the real firmware's state guards
        /// (<see cref="AccpCommandGuards"/>) before it is carried out, and a refused command is
        /// answered with the Messnak the real card sends. Config key <c>accp_real_guards</c>;
        /// <c>off</c> compares a run against the old ack-everything behaviour.
        /// </summary>
        public bool RealAccpGuards { get; set; } = true;

        /// <summary>Firmware cell 0x1143A6: CMSYSPAR has been received since the last reset.</summary>
        private bool _systemParametersGiven;

        /// <summary>
        /// TRUE once the microprogram has been started (STAMIC0/CONTMIC/RESTMIC) and FALSE while it
        /// is stopped, which is the gate <see cref="ServiceMicrocodeOnClock"/> gives up on.
        /// </summary>
        /// <remarks>
        /// Exposed for diagnostics 2026-09-07: on the microword round the run can die at the first
        /// `status` with "Error when loading Control Store", and whether the microcode was allowed
        /// to execute at all is the first thing that has to be known. It was previously visible
        /// only as a private field, so the question could not be answered from a log.
        /// </remarks>
        public bool MicroprogramRunning => _microprogramRunning;

        /// <summary>True after the ENABLE KICKS command: AIB words go straight to the octobus.</summary>
        public bool KicksEnabled => _kicksEnabled;

        /// <summary>Last complete multibyte message consumed by the ACCP itself (OMD 0/3), or null.</summary>
        public byte[]? LastAccpMessage => _lastAccpMessage;

        /// <summary>
        /// System parameters returned by micro command 1 (three 16-bit words).
        /// Loaded by the ND-120 with LOAD SYSTEM PARAMETERS in a real system.
        /// </summary>
        public ushort[] SystemParameters { get; } = new ushort[3];

        /// <summary>ASTS value returned by micro command 2 (only valid after memory error in real HW).</summary>
        public ushort AccpStatus { get; set; }

        /// <summary>BADAP status returned by micro command 2 (slot number in bits 12-8).</summary>
        public ushort BadapStatus { get; set; }

        /// <summary>CPU type (bits 6-4) and model (bits 3-0) returned by micro command 3.</summary>
        public ushort CpuTypeAndModel { get; set; }

        /// <summary>The attached ND-5000 CPU, or null.</summary>
        public IND500Cpu? Cpu => _cpu;

        #endregion

        #region Construction / Attachment

        /// <summary>
        /// Create an ND-5000 octobus station.
        /// </summary>
        /// <param name="stationNumber">Station number, 70-76 octal = 56-62 decimal (default 56 = 70B)</param>
        public OctobusND5000Station(byte stationNumber = DefaultStationNumber)
            : base(stationNumber, OctobusStationType.ND5000_CPU)
        {
            // Get-module-type reply (OMD-0 command 0x1A): this station IS the
            // ACCP baby card - override the base's uncertain default of 1.
            ModuleTypeCode = 3;

            // O1: the shared mailbox servicer - the C# replacement for the SAMSON
            // microcode's IDLE->ACTIVATE->MSG dispatch loop, same engine the ND500
            // 3022 uses (Nd500MicrocodeServicer behind IServicerHost). Generation
            // defaults to ND5000 on the station (architecture doc §7.3);
            // inactive until AttachSharedMemory + ConfigureMailbox are called.
            _servicer = new Nd500MicrocodeServicer(this, Nd500Generation.ND5000);

            // 3RMICV (read-microprogram-version / watchdog) CPUPAR reply. Default was 0,
            // which reads as "no CPU type/model" = a "Wrong microprogram" trigger once the
            // read reaches us. 0x0038 = the packed ND-5800 model byte (type 3, model 8), which
            // is what the microcode's CPU_READ stores in srf[0o2015] from the ACCP's command-3
            // answer (see TryCpuParForModelByte). It was 0x03E1 (001741B) until 2026-11-03 -
            // the CPUMOD08 constant, which goes to srf[0o2014] instead, and which made the
            // NUCLEUS server refuse the machine. MicroVersion default 027232B is already in the
            // model-8 range.
            // NOTE (Task #16): this is now only the FALLBACK default. Once the control store is
            // loaded, DeriveCpuIdentityFromControlStore() (called at STAMIC0) re-sources BOTH
            // MicroVersion (CS word 1) and CpuParameter (per-model, from CS word 7) - unless an
            // operator set them explicitly (Task #9). This constant stands only before CS-load.
            _servicer.CpuParameter = 0x0038; // ND-5800 packed model byte (pre-CS-load fallback)
        }

        /// <summary>
        /// Attach the ND-5000 CPU to this station - same pattern as
        /// NDBusND500IF.AttachCpu for the 3022/5015 generation:
        /// subscribe to the CPU's TagWritten event for the CPU -> bus direction.
        ///
        /// EMULATOR CONVENTION: for the octobus generation the TagWritten payload
        /// is the 16-bit word the microcode writes to AIB (D,SPEC,AIB). There is
        /// no TAG register on the ND-5000; this reuses the IND500Cpu contract so
        /// both SimulatedND500 and CpuND500 plug in unchanged.
        /// </summary>
        public void AttachCpu(IND500Cpu cpu)
        {
            // Unsubscribe from previous CPU if any
            if (_cpu != null)
            {
                _cpu.TagWritten -= OnCpuWritesAib;
            }

            _cpu = cpu;

            if (_cpu != null)
            {
                _cpu.TagWritten += OnCpuWritesAib;

                // O1: hand the shared MPM RAM to the CPU's Port B when it was
                // attached before the CPU (same one-backing-array rule as
                // NDBusND500IF.AttachCpu).
                if (_mpm.Ram != null)
                {
                    _cpu.SetMpmMemory(_mpm.Ram, _mpm.Size);
                }
            }
        }

        /// <summary>
        /// CPU event handler: the microcode wrote a word to AIB (via WriteTag).
        /// </summary>
        private void OnCpuWritesAib(ushort value)
        {
            MicroWriteAib(value);
        }

        /// <summary>
        /// R2: ONE-CALL production wiring for a REAL CpuND500 on this station.
        /// This is the enforcement point for the threading invariant the whole
        /// no-reentrancy argument rests on (validation flag 6, octobus session
        /// 2026-07-17): DrainDoorbells runs ONLY on the CPU's run thread, at
        /// park time - NEVER from the ND-100 device thread. Wires, in order:
        ///  1. AttachCpu: TagWritten (AIB direction) + MPM Port B (one array).
        ///  2. Nd500CpuProcessBridge: start / MON / restart / trap seams
        ///     (attaching it disables the emulated SINTRAN MON layer outright).
        ///  3. MailboxDoorbell -&gt; cpu.WakeRunThread (kicks wake the thread).
        ///  4. cpu.OnRunThreadPark -&gt; DrainDoorbells (the ONLY legal caller in
        ///     threaded mode - the microcode's IDLE poll on the CPU's own time).
        ///  5. Starts the run thread PARKED (StopMode.WAIT = the IDLE state);
        ///     the first doorbell/taken start un-parks it.
        /// </summary>
        /// <param name="cpu">The real ND-500/5000 CPU instance (one per station).</param>
        /// <param name="startRunThread">false = deterministic single-threaded mode:
        /// no thread, the caller drives ServiceMailbox/RunUntilStop itself (tests).</param>
        /// <returns>The bridge (caller keeps it for Detach on teardown).</returns>
        public Nd500CpuProcessBridge AttachRealCpu(CpuND500 cpu, bool startRunThread = true)
        {
            if (cpu == null)
                throw new ArgumentNullException(nameof(cpu));

            AttachCpu(cpu);
            var bridge = new Nd500CpuProcessBridge(cpu, _servicer);

            // The CPU plays the MICROCODE's role for the monitor calls the microcode
            // screens itself, and those differ per generation - so it has to know which
            // machine it is. Copied from the servicer rather than decided here, so there
            // is one authority and the two cannot drift apart.
            cpu.Generation = _servicer.Generation;

            if (startRunThread)
            {
                MailboxDoorbell += cpu.WakeRunThread;
                cpu.OnRunThreadPark = () => DrainDoorbells();

                // Park before starting: a fresh CPU has no context, and the run
                // thread executes whenever stopMode == NONE - without the WAIT
                // bit it would immediately execute from an empty PC. WAIT here
                // IS the microcode's IDLE state; a taken start clears it. Routed
                // through the interface ParkOnIdle() so the microcode adapter can
                // honour "park" as holding its tick loop instead.
                cpu.ParkOnIdle();
                cpu.StartRunThread($"ND5000-CPU-st{StationNumber}");
            }

            return bridge;
        }

        /// <summary>
        /// The microword-CPU counterpart of <see cref="AttachRealCpu"/>: wires a real
        /// <see cref="RetroCore.CPU.Microcode.ND5000UC.CpuND5000UC"/> - executing the actual
        /// MICRO-5800 control store - onto this station in place of the functional CpuND500.
        /// </summary>
        /// <param name="cpu">
        /// The microword CPU, with its control store, <c>Memory</c> and ACCP already wired.
        /// </param>
        /// <param name="memory">
        /// The memory both sides address. This is the SAME object as <c>cpu.Memory</c>; it is
        /// passed explicitly because the bridge writes the message and the restart write-backs
        /// through it and must not have to reach into the CPU for them.
        /// </param>
        /// <param name="startRunThread">
        /// <c>false</c> = deterministic single-threaded mode: no thread, the caller drives the
        /// tick loop itself (tests). <c>true</c> = start the adapter's run thread, parked.
        /// </param>
        /// <returns>The bridge and the adapter, for teardown.</returns>
        /// <remarks>
        /// <para>
        /// The wiring mirrors <see cref="AttachRealCpu"/> step for step, including the invariant
        /// that <c>DrainDoorbells</c> runs ONLY on the CPU's own thread at park time.
        /// </para>
        /// <para><b>What is deliberately NOT wired</b>
        /// <c>AttachCpu</c> (TagWritten + MPM Port B) is not called: it takes an
        /// <c>IND500Cpu</c>, a transport-oriented interface the microword CPU does not
        /// implement, and the microword CPU reaches memory through its own
        /// <c>IMicroMemory</c> instead. Sharing one backing store between the station and that
        /// memory is the caller's job. Stated here rather than papered over, because a silently
        /// unshared window would look like a CPU that reads zeros.
        /// </para>
        /// </remarks>
        public (Nd5000CpuProcessBridge bridge, CpuND5000Adapter adapter) AttachMicrocodeCpu(
            RetroCore.CPU.Microcode.ND5000UC.CpuND5000UC cpu,
            RetroCore.CPU.Microcode.ND5000UC.IMicroMemory memory,
            bool startRunThread = true)
        {
            if (cpu == null)
            {
                throw new ArgumentNullException(nameof(cpu));
            }
            if (memory == null)
            {
                throw new ArgumentNullException(nameof(memory));
            }

            Nd5000CpuProcessBridge bridge = new Nd5000CpuProcessBridge(cpu, memory, _servicer);
            CpuND5000Adapter adapter = new CpuND5000Adapter(cpu);

            // Take over the CPU's access-module registers as THE AOB/AIB/flag state.
            // Without this the station and the microcode each kept their own copy and
            // nothing the ACCP staged was ever visible to A,SPEC,AFLAG / A,SPEC,AOB.
            AttachAccessModule(cpu.Regs.Access);

            // The station always holds the adapter (hence the CPU) so the CLOCK-DRIVEN path
            // (ServiceMicrocodeOnClock, called from NDBusOctobus.Clock) can tick the microcode on the
            // machine's single clock thread. This is the deterministic model - the microword CPU is a
            // clocked component, exactly like every other CPU in this emulator, NOT a free-running
            // thread that races the ND-100. See ServiceMicrocodeOnClock.
            _microcodeAdapter = adapter;
            _microcodeBridge = bridge;   // ServiceMicrocodeOnClock reads bridge.RestartPending to resume after a MON

            if (startRunThread)
            {
                // LEGACY free-running-thread path (kept for the functional-CPU lifecycle contract; the
                // microword octobus attach now passes startRunThread:false and clocks the CPU instead).
                // Wake through the GATE, not straight onto the adapter: a mailbox doorbell must not
                // start the tick loop while the microprogram is stopped (during CS-load, pre-STARTMIC),
                // or the running microcode races the CMWWC control-store DMA. See
                // WakeMicrocodeAdapterIfRunning + the STOPMIC/STARTMIC arms.
                MailboxDoorbell += WakeMicrocodeAdapterIfRunning;
                adapter.OnRunThreadPark = () => DrainDoorbells();

                // Park before starting, exactly as the functional path does: a fresh CPU has no
                // context, and an unparked tick loop would run the microcode's IDLE poll against
                // an empty mailbox from the first instant. It stays parked until STARTMIC (which
                // sets _microprogramRunning and wakes it) - matching real HW, where the microcode
                // does not execute until STARTMIC.
                adapter.ParkOnIdle();
                adapter.StartRunThread($"ND5000-uCPU-st{StationNumber}");
            }

            return (bridge, adapter);
        }

        /// <summary>
        /// Wake the microword CPU's tick loop ONLY when the microprogram is running (post-STARTMIC).
        /// Wired to <c>MailboxDoorbell</c> in place of the adapter's raw <c>WakeRunThread</c>.
        /// </summary>
        /// <remarks>
        /// Real HW gate: "Nothing reads AFLAG before STARTMIC - the scan lives in the running
        /// microprogram's idle loop" (octobus-nd5000). SINTRAN brings the CPU up as
        /// STOPMIC -> CMWWC (control-store DMA) -> STARTMIC. If a mailbox doorbell (or a stray kick)
        /// woke the tick loop during the CS-load window, the microcode idle loop would execute
        /// against the very control store <see cref="ServiceControlStoreWrite"/> is DMAing into,
        /// yielding "Error when loading Control Store" and an ND-500 timeout. Gating the wake on
        /// <see cref="_microprogramRunning"/> keeps the CPU stopped through CS-load, exactly like
        /// the real machine; STARTMIC then both sets the flag and wakes the loop.
        /// </remarks>
        private void WakeMicrocodeAdapterIfRunning()
        {
            if (_microprogramRunning)
            {
                _microcodeAdapter?.WakeRunThread();
            }
        }

        #endregion

        #region ACCP control (ND-120 / machine side)

        /// <summary>
        /// ENABLE KICKS: issued by the ND-120 when the OS is to be started.
        /// Enables direct octobus forwarding of AIB data and delivery of
        /// octobus messages to the microprogram (chapter 5.3, ENABLE KICKS).
        /// </summary>
        public void EnableKicks()
        {
            _kicksEnabled = true;
#if DEBUG_DETAIL
            Log("ENABLE KICKS - AIB now forwards directly to octobus, kicks delivered to microprogram");
#endif
        }

        /// <summary>
        /// DISABLE KICKS: back to test/init mode. Octobus messages other than
        /// multibyte for OMD 3 are ignored in this mode.
        /// </summary>
        public void DisableKicks()
        {
            _kicksEnabled = false;
#if DEBUG_DETAIL
            Log("DISABLE KICKS - back to test/init mode");
#endif
        }

        /// <summary>
        /// Continue ACCP: leave the idle loop (emergency 242B = EBIT|CMACO,
        /// the "continue accp" frame CH5CPUPRESENT sends after master clear).
        /// </summary>
        public void ContinueAccp()
        {
            _accpIdle = false;
        }

        /// <summary>
        /// Reset the station state (master clear). Clears buffers and flags,
        /// disables kicks (back to test/init mode) and leaves the idle state.
        /// </summary>
        public void ResetStation()
        {
            _aobQueue.Clear();
            _aob = 0;
            _aobf = false;
            _atrap = false;
            _omess = false;
            _aib = 0;
            _aibf = false;
            _accpTrap = false;
            _kicksEnabled = false;
            _accpIdle = false;
            _accpMessage.Reset();
            // Master clear stops the microprogram and forgets the parameter pointer.
            _microprogramRunning = false;
            // Park the microword tick loop so a master-cleared CPU is stopped (invariant:
            // stopped microprogram => parked loop). No-op on the functional path / before attach.
            _microcodeAdapter?.ParkOnIdle();
            _accpParameterPointerSet = false;
            _systemParametersGiven = false;   // a master clear restarts the firmware; cell 0x1143A6 is RAM

            // Clear the microcode's view too. Leaving AOBF or AIBF standing in the
            // access module after a master clear would strand the ACCP_READ /
            // ACCP_WRITE spin loops on a buffer the ACCP no longer believes in.
            if (_access != null)
            {
                _access.Aob = 0;
                _access.AobFull = 0;
                _access.Atrap = 0;
                _access.Aib = 0;
                _access.AibFull = 0;
            }
#if DEBUG_DETAIL
            Log("Station RESET (master clear): buffers/flags cleared, kicks disabled, ACCP not idle");
#endif
        }

        #endregion
    }
}
