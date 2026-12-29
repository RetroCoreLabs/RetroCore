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

        // ---- Bidirectional ACCP exchange trace (diagnostic) ----
        // The old FrameObserved capture logged ONLY ND-100 -> station frames; our
        // REPLIES (Messack/Messnak/VPARP echo/presence ACK) were never captured, so
        // we could not tell what byte the swapper's CS-load model check actually
        // reads. This ring records BOTH directions as decoded multibyte messages so
        // the harness can pin exactly which command carries the CPU type/model byte
        // that gates "Wrong microprogram" (EWRON) [J04 monitor carve 2026-07-19].
        private readonly List<string> _accpExchangeLog = new List<string>();
        private const int ACCP_EXCHANGE_LOG_CAP = 20000;

        /// <summary>Record one decoded ACCP multibyte exchange (either direction).</summary>
        /// <param name="outbound">true = station -> ND-100 (our reply); false = ND-100 -> station.</param>
        /// <param name="omd">The OMD the message is addressed to (reply-to OMD for outbound).</param>
        /// <param name="payload">The message body bytes (command + params, or reply status + params).</param>
        /// <param name="note">Short human label, e.g. the decoded command name.</param>
        private void RecordAccpExchange(bool outbound, int omd, byte[] payload, string note)
        {
            if (_accpExchangeLog.Count >= ACCP_EXCHANGE_LOG_CAP)
                return;
            // Build a compact hex dump WITHOUT LINQ/foreach allocation churn.
            var sb = new System.Text.StringBuilder(payload.Length * 3 + 32);
            sb.Append(outbound ? "OUT " : "IN  ");
            sb.Append("omd=");
            sb.Append(omd);
            sb.Append(" [");
            for (int i = 0; i < payload.Length; i++)
            {
                if (i != 0) sb.Append(' ');
                sb.Append(payload[i].ToString("X2"));
            }
            sb.Append("] ");
            sb.Append(note);
            _accpExchangeLog.Add(sb.ToString());
        }

        /// <summary>Snapshot the bidirectional ACCP exchange trace (oldest -&gt; newest).</summary>
        public string[] SnapshotAccpExchangeLog()
        {
            return _accpExchangeLog.ToArray();
        }

        /// <summary>Decode an ACCP OMD-3 command byte to its mnemonic (octal/hex in the name).
        /// Codes from N500-SYMBOLS CM* table [V] + ND-05.020.01 §5.3. Unknown codes matter:
        /// the swapper's CPU type/model read that gates "Wrong microprogram" (EWRON) may be
        /// a code we do not yet name - flag it explicitly so a run surfaces it.</summary>
        private static string AccpCommandName(byte command)
        {
            switch (command)
            {
                // Names/codes per manual ND-05.017.01 appendix A.3 "Commands Received by ACCP on
                // the Octobus" - the authoritative table. Several earlier guesses were wrong and
                // are corrected here (notably 033B = RUNSELFT, NOT "STARTMIC"; the real
                // start-microprogram command is 066B STAMIC0).
                case 0x0D: return "RSSYSPAR(015B/ReadSysPar)";
                case 0x0E: return "LSSYSPAR(016B/LoadSysPar)";
                case 0x0F: return "ECHO(017B)";
                case 0x10: return "REOD(020B/ReadEodLevels)";
                case 0x11: return "LPARPNT(021B/LoadParamPtr)";
                case 0x12: return "VERPAP(022B/VerifyParamPtr)";
                case 0x13: return "LCS0(023B/LoadCSviaMPM)";
                case 0x14: return "LCS1(024B/LoadCSdirect)";
                case 0x15: return "DUC0(025B/DumpCSviaMPM)";
                case 0x16: return "DCS1(026B/DumpCSdirect)";
                case 0x1B: return "RUNSELFT(033B/ReadSelftestStatus)";
                case 0x1C: return "STOPMIC(034B)";
                case 0x1D: return "CONTMIC(035B)";
                case 0x1E: return "RESTMIC(036B)";
                case 0x1F: return "ALIVE(037B)";
                case 0x29: return "LMODE(051B/WriteMode)";
                case 0x2A: return "LOON(052B/WriteCon)";
                case 0x2D: return "SETTRAC(055B/SetTraceSel)";
                case 0x30: return "READSELFT(060B/ReadSelftestStatus)";
                case 0x31: return "ENKICK(061B)";
                case 0x32: return "DISKICK(062B)";
                case 0x36: return "STAMIC0(066B/StartMicDirect)";
                case 0x39: return "CPURES(071B/ResetND5000Cpu)";
                case 0x3A: return "TESTMPM(072B/TestMultiport)";
                case 0x3B: return "DCCD(073B/DumpCCdirect)";
                case 0x3C: return "DUCC(074B/DumpCCviaMPM)";
                case 0x3D: return "PRGMVERS(075B/ReadAccpPrgmVersion)";
                case 0x3E: return "CPUMODEL(076B/ReadCpuModel)";
                default: return "UNKNOWN(0x" + command.ToString("X2") + " = " + Numeric.Num2Str(command) + ")";
            }
        }

        // (The station that sent the SOMB of the message being collected - the
        // reply target - is _accpMessage.Source on the shared collector above.)

        // ---- ACCP control-store-load state [V CARVE-ANSWER-OCTOBUS-CSLOAD-MICROSTART-2026-07-18.md] ----
        // LPARP (021B) loads a 4-byte MFbus parameter-area pointer; VPARP (022B) must
        // read the 32-bit word SINTRAN wrote there and echo it back (self-consistency
        // check) - the ONE ACCP command a canned Messack cannot satisfy.
        private uint _accpParameterPointer;
        private bool _accpParameterPointerSet;

        // ND-100 physical BYTE address of ND-500 physical address 0 - what SINTRAN calls ADRZERO,
        // set by the ND-500 monitor command DEFINE-MEMORY-CONFIGURATION and reported by
        // MEMORY-CONFIGURATION as "ND-500 address zero".
        //
        // IT IS NOT A CONSTANT AND IT IS NOT THE WINDOW BASE. Measured live 2026-08-27 on two
        // machines booting the SAME pack:
        //     ND-100 memory 2048 KB -> "ND-500 address zero: 004100" = page 2112 = 0x00420000
        //     ND-100 memory 4096 KB -> "ND-500 address zero: 010000" = page 4096 = 0x00800000
        // Resolving an ACCP parameter pointer as _mpm.Start + pointer therefore reads the right
        // cell on the first machine and a cell 0x3E0000 too low on the second - which is exactly
        // "Verification of ACCP parameter pointer failed", with a pointer value that looks
        // perfectly sensible in the log. Zero means "not calibrated yet"; the window base is used
        // until CalibrateNd500Zero finds the real one.
        private uint _nd500ZeroByte;

        /// <summary>
        /// ND-100 physical byte address of ND-500 physical address 0 (ADRZERO), or the window base
        /// while it is still uncalibrated.
        /// </summary>
        public uint Nd500ZeroByte => _nd500ZeroByte != 0 ? _nd500ZeroByte : _mpm.Start;

        /// <summary>
        /// Resolve an ND-500-relative byte offset to an ND-100 physical byte address.
        /// </summary>
        /// <param name="nd500ByteOffset">
        /// The offset as the ND-500 side sees it, with ND-500 physical address 0 as zero.
        /// </param>
        /// <returns>
        /// The ND-100 physical byte address of that cell.
        /// </returns>
        private uint ResolveNd500Byte(uint nd500ByteOffset) => Nd500ZeroByte + nd500ByteOffset;

        // Modeled control store: 16384 microwords x 128-bit = 8 halfwords each = 256 KB.
        // We do NOT emulate microcode; this exists ONLY so the CS-load round-trip
        // (CMWWC MPM->store, CMRWC store->MPM) makes SINTRAN's ND-100-side read-back
        // checksum self-consistent [carve CS-load-CHECKSUM 2026-07-19]. Allocated lazily
        // on the first CMWWC pulse.
        private const int ControlStoreHalfwords = 16384 * 8;

        // The microwords the EMULATED ACCP path staged, as halfwords. Filled by
        // ServiceControlStoreWrite (the CMWWC command SINTRAN sends over the octobus) and
        // used for the DUCS read-back checksum. This is a staging buffer, not the machine's
        // control store.
        private ushort[]? _controlStore;

        // The ND-5000's REAL control store, when one is attached. Preferred over the staging
        // buffer for every read.
        //
        // WHY: the station used to read its own array for the mailbox base, the MMS pointers
        // and the CPU identity, while the real firmware loads a genuine ControlStore through
        // Nd5000ControlStoreSink. That is two control stores, and the config values the
        // station hands the servicer would come from whichever one happened to be filled.
        // Same defect shape as the AOB/AFLAG duplication: one piece of hardware, two models.
        private RetroCore.CPU.Microcode.ND5000UC.ControlStore? _realControlStore;

        // Short read-capture window armed by CMRWC(0x15): logs the next few MPM reads so we
        // can see where JRWCS reads the control-store dump (region 25) + addend (region 23).
        private int _captureReadsRemaining;

        // Block-coverage detector for JRWCS's read-back (030-S3SM5:045771). The sum loop
        // (046036-046045) reads N*8 words from region-25, but a CONCURRENT reader interleaves
        // (observed 0x45D8xx reads spliced with 0xB9xxxx), so a naive consecutive-run detector
        // never completes. Instead we record every captured word address into a set (armed per
        // CMRWC) and emit any 8-word-aligned block once ALL 8 words have been seen - that block
        // is one 128-bit microword of region-25 (the read-back dump). The ND-100 is WORD-
        // addressed, so a microword's 8 halfwords are 8 consecutive word addresses B..B+7.
        private System.Collections.Generic.Dictionary<uint, byte>? _capSeen;      // word addr -> 1
        private System.Collections.Generic.HashSet<uint>? _capBlocksEmitted;      // 8-aligned bases already logged

        /// <summary>Called from the ND-100 read path for every MPM read; after a CMRWC(0x15)
        /// this records each read and emits any fully-covered 8-word block (a region-25 read-back
        /// microword) so we learn the runtime read-back buffer address despite interleaving.</summary>
        public void NoteMpmRead(uint addr, ushort val)
        {
            if (_captureReadsRemaining <= 0)
                return;
            _captureReadsRemaining--;

            // Tag every read with the ND-100 logical PC of the instruction doing it. DiagCurrentPC
            // is set to regs.PC at the top of each instruction's execution, so during this read it
            // identifies the SINTRAN routine reading the MPM. This is the ONLY reliable way to tell
            // JRWCS's region-25 sum loop (PC in the 030-S3SM5 CS-load range, ~046xxx octal) apart
            // from the CONCURRENT reader that interleaves byte-for-byte in the same window
            // [user-chosen PC-tagged capture 2026-07-19]. PIL disambiguates interrupt level too.
            ushort pc = RetroCore.CPU.ND100.CpuND100.DiagCurrentPC;
            byte pil = RetroCore.CPU.ND100.CpuND100.DiagCurrentPIL;

            if (_capSeen == null) _capSeen = new System.Collections.Generic.Dictionary<uint, byte>(512);
            if (_capBlocksEmitted == null) _capBlocksEmitted = new System.Collections.Generic.HashSet<uint>();
            _capSeen[addr] = 1;

            // Is the 8-word-aligned block containing addr now fully covered?
            uint baseAddr = addr & ~7u;
            if (!_capBlocksEmitted.Contains(baseAddr))
            {
                bool full = true;
                for (uint i = 0; i < 8; i++)
                    if (!_capSeen.ContainsKey(baseAddr + i)) { full = false; break; }
                if (full)
                {
                    _capBlocksEmitted.Add(baseAddr);
                    if (_accpExchangeLog.Count < ACCP_EXCHANGE_LOG_CAP)
                        _accpExchangeLog.Add($"REGION-25? full 8-word block base=0x{baseAddr:X8} lastPC={System.Convert.ToString(pc, 8)}o PIL={pil} (candidate read-back microword)");
                }
            }

            if (_accpExchangeLog.Count < ACCP_EXCHANGE_LOG_CAP)
                _accpExchangeLog.Add($"POST-CMRWC read PC={System.Convert.ToString(pc, 8)}o PIL={pil} 0x{addr:X8}=0x{val:X4}");
        }

        // ---- CS-load read-back INTERCEPTION (functional, not diagnostic) ----
        // The DUCS/CMRWC read-back checksum, as executed by JRWCS (030-S3SM5:045771) and verified
        // instruction-by-instruction on 2026-07-19:
        //   ABSRE @044613 block-moves N*8 control-store halfwords out of the parameter field into a
        //   local buffer; JRWCS sums them (@046036-046045); ABSLD @044656 then fetches the checksum
        //   ADDEND and the compare @046053 (`SKP IF DA UEQ ST`) requires addend == sum mod 2^16,
        //   else error code 4 = EILOCS "Checksum error".
        // The crucial (and long-missed) point: the addend is NOT a separate "region-23" buffer at
        // some private runtime address. ABSLD resolves the SAME LDDTX base as ABSRE and then adds
        // mem[B+100], which ABSRE's own epilogue (@044642-044644: index += count) has just advanced
        // to N*8. So the addend is simply THE WORD IMMEDIATELY AFTER the N*8 microword halfwords, in
        // the one parameter field the LPARP pointer designates - exactly as manual ND-05.020.01
        // sec 5.3.20 states: "the dumped N x (8 x 16b) microwords + checksum addend".
        // We therefore serve, at pb = MPM start + LPARP parameter pointer:
        //   halfwords [0 .. N*8-1] = the modeled control-store microwords
        //   halfword  [N*8]        = their 16-bit wrapping sum (the addend)
        // making the read-back self-consistent by construction. This is emulator-legitimate: we
        // model the ACCP's DMA effect on the parameter field, not its (never-dumped) firmware.
        private bool _ducsActive;             // a DUCS read-back is in progress
        private uint _ducsCsWord;             // control-store address of this read-back
        private int _ducsBlockBytes;          // served length = (N*8 + 1) halfwords * 2 bytes
        private uint _ducsR25BaseByte;        // read-back base = pb (MOVEW-verified, fixed)
        private int _ducsWords;               // N * 8 = number of microword halfwords read back
        private ushort _ducsAddend;           // checksum addend served at halfword index _ducsWords
        private int _ducsOverrideCount;       // DIAGNOSTIC: overrides served this DUCS
        private int _ducsCallCount;           // DIAGNOSTIC: DUCS activations seen

        /// <summary>Read-back interception for DUCS/CMRWC. While a DUCS is active, supply what
        /// JRWCS expects out of the parameter field: the control-store microwords, then their sum
        /// as the checksum addend in the word straight after them. Returns false (no override)
        /// for any address outside that block. ND-100 is big-endian, so
        /// ConvertToEndianWord(lo,hi)=(lo&lt;&lt;8)|hi => byte@even = high byte, byte@odd = low byte.</summary>
        /// <summary>
        /// Attach the ND-5000's real control store, making it the source for every
        /// control-store read this station does.
        /// </summary>
        /// <param name="store">
        /// The store a CpuND5000UC executes from - the same object
        /// <see cref="Nd5000ControlStoreSink"/> hands to the ACCP link.
        /// </param>
        /// <remarks>
        /// Optional. With nothing attached the station falls back to the staging buffer the
        /// emulated ACCP path fills, which is what the functional and unit-test setups use.
        /// </remarks>
        public void AttachControlStore(RetroCore.CPU.Microcode.ND5000UC.ControlStore store)
        {
            if (store == null)
            {
                throw new ArgumentNullException(nameof(store));
            }

            _realControlStore = store;
        }

        /// <summary>
        /// True when a control store of either kind is available to read.
        /// </summary>
        private bool HaveControlStore => _realControlStore != null || _controlStore != null;

        /// <summary>
        /// Read one 16-bit slice of a 128-bit microword, from the real control store when one
        /// is attached and otherwise from the staging buffer.
        /// </summary>
        /// <param name="csWord">
        /// Microword address.
        /// </param>
        /// <param name="halfword">
        /// Slice index 0-7, where 0 is bits 127-112 and 7 is bits 15-0.
        /// </param>
        /// <returns>
        /// The slice, or zero when it is out of range or nothing has been loaded.
        /// </returns>
        /// <remarks>
        /// The word order (slice 0 = most significant) is confirmed three ways and is the same
        /// order the ACCP shifts halfwords in.
        /// </remarks>
        private ushort ReadCsHalfword(uint csWord, uint halfword)
        {
            if (halfword > 7)
            {
                return 0;
            }

            if (_realControlStore != null)
            {
                if (csWord >= RetroCore.CPU.Microcode.ND5000UC.ControlStore.WordCount)
                {
                    return 0;
                }

                // Slices 0-3 come out of the high 64 bits, 4-7 out of the low 64.
                ulong part = halfword < 4
                    ? _realControlStore.Hi[csWord]
                    : _realControlStore.Lo[csWord];
                int shift = 48 - (int)((halfword & 3u) * 16u);
                return (ushort)((part >> shift) & 0xFFFF);
            }

            if (_controlStore == null)
            {
                return 0;
            }

            uint idx = csWord * 8u + halfword;
            return idx < ControlStoreHalfwords ? _controlStore[idx] : (ushort)0;
        }

        public bool TryOverrideMpmRead(uint byteAddr, bool isByte, ref ushort value)
        {
            if (!_ducsActive || !HaveControlStore)
                return false;

            // The read-back block is the FIXED parameter-area base pb (MOVEW-verified: ABSRE's
            // block-move source is physical word 0x210400 = byte 0x420800 = pb). Halfword i sits at
            // pb + i*2; the block runs one word PAST the microwords to cover the addend.
            if (byteAddr >= _ducsR25BaseByte && byteAddr < _ducsR25BaseByte + (uint)_ducsBlockBytes)
            {
                uint k = byteAddr - _ducsR25BaseByte;   // byte offset within the served block
                uint wi = k >> 1;                        // halfword index
                ushort w;
                if (wi >= (uint)_ducsWords)
                {
                    // THE CHECKSUM ADDEND - the word right after the microwords (see the block
                    // comment on these fields for why it is here and not in a separate buffer).
                    // Verified failing case before this was served: ABSLD read a stale 0x0080
                    // (= N=128, left behind by the preceding CMWWC) against a correct sum 0xC7EA.
                    w = _ducsAddend;
                }
                else
                {
                    // The modeled control-store microword for this csWord, captured at CMWWC time.
                    // (The ND-100's own write-source staging buffer cannot be used as the source
                    // here: by DUCS time the parameter area has been reused and it is stale.)
                    w = ReadCsHalfword(_ducsCsWord, wi);
                }
                value = isByte ? (ushort)((byteAddr & 1) == 0 ? (w >> 8) : (w & 0xFF)) : w;
                _ducsOverrideCount++;
                if (_ducsOverrideCount <= 20 && _accpExchangeLog.Count < ACCP_EXCHANGE_LOG_CAP)
                    _accpExchangeLog.Add($"DUCS-OVR #{_ducsOverrideCount} addr=0x{byteAddr:X8} wi={wi} cs=0x{w:X4} val=0x{value:X4} isByte={isByte}");
                return true;
            }
            return false;
        }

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

        #region O1 mailbox layer (shared servicer host - octobus generation)

        // The octobus carries no data (ND-05.020.01 ch. 5.3): the whole mailbox
        // lives in MPM-5 shared memory. Layout [NPL-V + microcode V, architecture
        // doc §7.2]: GLOBAL header (X5SEM@word 0, X5HEN@3, X5FYL@4, X5MXF@5,
        // X5FIF ring base@6-7) in stride slot 0; per-CPU extension blocks at
        // slot CPUNO (stride 200B words = 256 bytes): X5BEX queue head@0-1,
        // X5ACT work flag@word 5, X5PRO@6, X5CLR@10B, X5CCL@11B.
        // Doorbell protocol: SINTRAN's ACT51 writes X5ACT := 0 (idle-wakeup, NO
        // kick); the microcode IDLE loop POLLS X5ACT, re-arms it to 1 and walks
        // the X5BEX chain. The kick (N100KICK=1) is the PREEMPT path only.
        // ServiceMailbox() below is one poll iteration - R1's CPU thread becomes
        // the caller (mirroring the real IDLE loop); until then tests and the
        // kick handler drive it.

        private Nd500MicrocodeServicer _servicer;

        // The shared MPM view (backing RAM + window bounds + big-endian word
        // access + the X5SEM lock domain). Shared helper, not station-local
        // duplication - the SCSI DIOC's NUCLEUS client composes the same type.
        private readonly MpmWindow _mpm = new MpmWindow();

        private uint _mailboxHeaderBase;   // full emulator byte address; 0 = unconfigured
        private uint _extBlockBase;        // this CPU's extension block; 0 = unconfigured
        private int _cpuNumber = 1;        // CPUNO, 1-based (stations 070-073 = CPUNO 1-4)

        /// <summary>Mailbox global-header byte address, 0 = unconfigured. Read-only observable
        /// for tests / diagnostics; set by ConfigureMailbox[FromControlStore].</summary>
        public uint MailboxHeaderBase => _mailboxHeaderBase;

        /// <summary>This CPU's extension-block byte address (= header + CPUNO*256), 0 = unconfigured.
        /// Read-only observable; X5ACT lives at ExtBlockBase + 0x0A.</summary>
        public uint ExtBlockBase => _extBlockBase;

        /// <summary>
        /// The LSYSPAR word 1 captured from the CMSYSPAR multibyte (= 5OMDNO&lt;&lt;8,
        /// SINTRAN's runtime-allocated receive OMD [NPL-V CON5IDENT]). Feeds the
        /// GIVEINT interrupt word - NEVER hardcoded (live machine happens to be
        /// 5OMDNO=10B giving the observed 100401B).
        /// </summary>
        public ushort LSysparWord1 { get; private set; }

        // The atomicity domain for the X5SEM semaphore on this station is the MPM
        // window's SyncRoot (_mpm.SyncRoot). F-oct-2 audit item: when the ND-100
        // CPU core's TSET/TSETP touches MPM addresses from another thread, it must
        // synchronize through THIS object - a lock on one side of the race is no
        // lock at all. Sharing the window's single lock keeps the semaphore ops
        // and the activation-candidate critical sections in one domain.

        /// <summary>The shared mailbox servicer (generation override, diagnostics, MessageProcessed).</summary>
        public Nd500MicrocodeServicer Servicer => _servicer;

        // ── R1b threaded doorbell (kick side) ──
        // 0/1 flag set by the kick handler on the frame-delivery thread and
        // drained by DrainDoorbells() on the CPU thread. A single flag (not a
        // ring) is sufficient for kicks: multiple kicks before a drain collapse
        // into one walk, exactly like the real microcode - ACTIVATE walks the
        // WHOLE queue regardless of how many kicks arrived while busy.
        private int _kickDoorbellPending;

        /// <summary>
        /// Wake signal for a threaded consumer: subscribed by the CPU thread's
        /// waker (CpuND500.WakeRunThread). When null, kicks walk inline (the
        /// deterministic O1 mode). Fired on the frame-delivery thread - the
        /// subscriber must only signal, never do mailbox work here.
        /// </summary>
        public event Action MailboxDoorbell;

        /// <summary>
        /// DIAGNOSTIC: raised for EVERY inbound octobus frame this station receives
        /// (frame word + source station), before any decoding. Lets a test/harness
        /// trace exactly what the ND-100 (SINTRAN) sends to the ND-5000 - e.g. the
        /// CPU-presence probe behind the ND-500 monitor's "No ND-500(0) CPU found".
        /// </summary>
        public event Action<ushort, byte>? FrameObserved;

        /// <summary>
        /// Drain pending doorbells ON THE CALLING (CPU) THREAD: a pending kick
        /// walks the queue; then one X5ACT idle-poll iteration runs regardless
        /// (the microcode IDLE loop shape). Wire this as the CPU run thread's
        /// park hook (CpuND500.OnRunThreadPark) and/or call it from the idle
        /// loop.
        /// </summary>
        public bool DrainDoorbells()
        {
            bool any = false;
            if (System.Threading.Interlocked.Exchange(ref _kickDoorbellPending, 0) == 1)
            {
                any |= WalkQueue();
            }
            any |= ServiceMailbox();
            return any;
        }

        /// <summary>
        /// Bounded number of microwords to execute per ND-100 clock, mirroring
        /// <c>NDBusOctobus.AccpInstructionsPerClock</c>. 0 = the microword CPU is NOT clock-driven
        /// (parked, or the legacy run-thread mode). Set &gt; 0 by the microword attach to run the real
        /// SAMSON microcode deterministically on the machine's single clock thread. Tunable: larger =
        /// the microcode makes more progress per ND-100 instruction (services the mailbox sooner) at the
        /// cost of proportionally fewer ND-100 instructions per wall-clock second; smaller = the reverse.
        /// The per-clock BOUND is what makes clock-driven execution both non-starving and deterministic
        /// without any thread, park or doorbell.
        /// </summary>
        public int MicrowordInstructionsPerClock { get; set; }

        // MEASUREMENT ONLY (task #55, 2026-08-22, RULE #0 measure-before-build): total microword ticks
        // this station executed, and how many of those ticks were spent sitting at the microcode IDLE
        // poll (Mpc == 0o24670 = 0x29B8) with no mailbox work. If IdleTickCount ~= TickCount across a
        // slow console command, the microword CPU is burning host cycles spinning its 128-bit IDLE
        // microcode - the microword analog of the ND-100 level-0 idle-skip - and a microword idle-skip
        // would recover that wall-clock. Read as a delta across a phase (see MicroStateLine in the boot
        // probe test). No behaviour change; pure counters.
        public long MicrowordTickCount;
        public long MicrowordIdleTickCount;
        /// <summary>
        /// Times the PLOCK slice extension hit its bound with the memory lock still held
        /// (see CpuState.MemoryLockHeld). Should stay 0; a count means a read under modus bit 12
        /// was not followed by a write within 32 microwords.
        /// </summary>
        public int MicrowordPlockOverruns;
        private const ushort MicrowordIdleMpc = 0x29B8; // octal 024670 - the microcode IDLE poll entry

        /// <summary>
        /// The microcode's instruction-FETCH entry (octal 000202, labelled <c>NOOP</c> in
        /// MICRO-5800-B30.LABE) - a lone <c>G,OOPS</c> word, which is the word that fetches and
        /// dispatches the macro instruction at <c>Regs.P</c>.
        /// </summary>
        /// <remarks>
        /// This is where a MON-call resume must put <c>Mpc</c>. Every macro-code runner in the
        /// CPU.ND5000 test suite enters here for the same reason, so the value is well precedented
        /// rather than chosen - see <c>InstructionFamilyTests.NoopEntry</c> and its siblings.
        /// </remarks>
        private const ushort MicrowordFetchMpc = 0x82;  // octal 000202 - NOOP, the G,OOPS fetch word

        // ── MICROWORD IDLE-SKIP (task #55, 2026-08-22) ──────────────────────────────────
        // MEASURED: a slow ND-500 monitor command (e.g. STATUS) spins the microcode's IDLE poll
        // ~16.9M times = ~694M microword ticks (~165s of the 191s command), while SINTRAN slowly
        // prepares each octobus frame on the ND-100 side. The microcode idle loop (pseudocode §3.1)
        // is: IDLE_1 (024702) { SCAN_ACCP(); if mem[head_cell]!=0 activate; } - it makes NO progress
        // until SINTRAN queues work. So when the microcode Mpc sits at an idle-poll ANCHOR we run the
        // poll only once every MicrowordIdlePollDivisor ND-100 clocks and skip the microword ticks on
        // the others. While skipping we tick 0, so Mpc stays frozen at the anchor and the next clock
        // skips again - a clean ~divisor× cut. The microcode re-reads the mailbox head + ACCP flags on
        // each real poll, so new work is noticed within at most MicrowordIdlePollDivisor ND-100
        // instructions (negligible vs a million-instruction SINTRAN command). This is the microword
        // analog of the ND-100 level-0 idle fast-forward. DEFAULT OFF (opt-in) = zero regression
        // surface; enabled together with the ND-100 idle-skip by ND100Machine.TryEnableDeterministicIdleSkip.
        public bool MicrowordIdleSkipEnabled;
        public int MicrowordIdlePollDivisor = 64;   // skip 63 of every 64 idle clocks; ≤64-instr re-poll delay
        private long _idleClockCounter;
        public long MicrowordIdleSkipClocks;        // measurement: how many clocks were skipped
        // Per-reason diagnostic tallies (task #55): why an anchor-clock did NOT skip, so a single run
        // pins the blocking condition instead of guessing across 5-minute boots.
        public long MicrowordAnchorHits;            // clocks where Mpc was at an idle anchor
        public long MicrowordNoSkipAflag;           //   ...but AFLAG != 0 (ACCP work)
        public long MicrowordNoSkipX5act;           //   ...but X5ACT == 0 (activation pending)

        // The idle-poll anchor ranges (OCTAL, from the status Mpc histogram + microcode LABE): the
        // SCAN_ACCP poll (016554-016564 = 0x1D6C-0x1D74) and the IDLE/IDLE_1 spin (024670-024720 =
        // 0x29B8-0x29D0). Both are idle-EXCLUSIVE - macrocode execution never sits here - so throttling
        // when Mpc is in either range can never slow a running process. (The 0o104/0o105 constant-pool
        // words the idle cycle also touches are SHARED with real code and are deliberately NOT anchors.)
        private static bool IsMicrowordIdleAnchor(ushort mpc)
            => (mpc >= 0x1D6C && mpc <= 0x1D74) || (mpc >= 0x29B8 && mpc <= 0x29D0);

        // The microcode's OWN idle condition (task #55, 2026-08-22): the ex-queue head X5BEX (2 words at
        // _extBlockBase) is EMPTY when it reads 0xFFFFFFFF (-1) or 0 - exactly WalkQueue's own empty test.
        // A valid address = a queued message (a mailbox activation, INCLUDING the 3RMICV watchdog, which
        // queues a message), so gating the idle-skip on this catches every activation with ZERO latency
        // and correctly reports idle. This REPLACES the earlier X5ACT proxy, which was wrong: X5ACT!=0
        // held during status idle (skip engaged) but X5ACT stuck at 0 through give-pages (skip blocked)
        // even though the queue was empty and the microcode was idle-looping the SAME spin - MEASURED.
        private bool MailboxQueueEmpty()
        {
            if (_extBlockBase == 0) return false;             // base unknown -> treat as work (never skip)
            uint bex = ((uint)ReadNd100Word(_extBlockBase) << 16) | ReadNd100Word(_extBlockBase + 2);
            return bex == 0xFFFFFFFF || bex == 0;             // -1 [V] empty; 0 = uninitialized guard
        }

        // MICROWORD Mpc HISTOGRAM (task #55, 2026-08-22): status was measured at 694M microword ticks
        // with uIdle(=Mpc 0x29B8)=54 - so the spin is NOT the 0x29B8 IDLE entry but SOME OTHER microcode
        // loop (the after-status Mpc was 0o16564, in the SCAN_ACCP poll region 0o16554). To NAME the exact
        // spin addresses we tally ticks per Mpc into a flat 16384-entry array (one array-increment per tick
        // when enabled; the store is the whole control store). Read the top-N after a slow command to see
        // which microwords burn the 694M ticks - the microword analog of the ND-100 PC histogram. Default
        // OFF (null) so a normal run pays nothing; the boot probe allocates + reads it around the phase.
        public long[] MicrowordMpcHist;

        // Last exception a clocked microword tick threw (an unimplemented microword etc.). Captured so a
        // fault on the machine clock thread leaves a breadcrumb and stops the CPU, instead of taking the
        // whole emulator process down (this runs on the ND-100's own thread now).
        private Exception _lastMicrocodeError;

        /// <summary>The last fault thrown by a clock-driven microword tick, or null.</summary>
        public Exception LastMicrocodeError => _lastMicrocodeError;

        /// <summary>The microcode Mpc at the moment <see cref="LastMicrocodeError"/> was thrown.</summary>
        public ushort LastMicrocodeErrorMpc { get; private set; }

        /// <summary>
        /// CLOCK-DRIVEN microword execution - called once per ND-100 clock from
        /// <c>NDBusOctobus.Clock()</c>. Advances the real SAMSON microcode by up to
        /// <see cref="MicrowordInstructionsPerClock"/> microwords ON THE SAME SINGLE THREAD as the
        /// ND-100 - no run thread, no doorbell, no park, no race. The microcode itself runs its IDLE
        /// poll, walks the mailbox and answers, so it REPLACES the C# servicer (<c>ServiceMailboxOnClock</c>
        /// stays false in this mode). Gated on <c>_microprogramRunning</c> so the CPU stays stopped through
        /// the CS-load window (STOPMIC -&gt; CMWWC -&gt; STARTMIC), exactly like real hardware where the
        /// microcode does not execute until STARTMIC.
        /// </summary>
        public void ServiceMicrocodeOnClock()
        {
            int budget = MicrowordInstructionsPerClock;
            if (budget <= 0 || _microcodeAdapter == null || !_microprogramRunning)
                return;

            RetroCore.CPU.Microcode.ND5000UC.CpuND5000UC cpu = _microcodeAdapter.Cpu;

            // MICROWORD IDLE-SKIP (task #55): when the microcode is parked at its idle-poll anchor with
            // NOTHING pending, only actually run the poll every MicrowordIdlePollDivisor-th ND-100 clock -
            // skip the ticks on the others so a slow ND-500 command does not burn ~694M idle microword
            // ticks. "Nothing pending" must mirror EXACTLY the two cells the idle poll itself checks, or a
            // late answer trips SINTRAN's watchdog into a timeout/restart livelock (MEASURED: with only an
            // AFLAG guard, status hung >13min because the 3RMICV watchdog activates via X5ACT - NOT an
            // AFLAG bit - and got answered up to a divisor late). So gate on ALL of:
            //   * AFLAG == 0            - no ACCP work (AOBF/AIBF/ATRAP/OCB), the SCAN_ACCP path;
            //   * _activationPending==0 - no doorbell already signalled but undrained;
            //   * X5ACT (ext+0x0A) != 0 - no mailbox activation pending. X5ACT==0 is EXACTLY what SINTRAN
            //     writes to activate (incl. the 3RMICV watchdog); ServiceMailbox uses the same test. We
            //     read the cell DIRECTLY (not via the frozen microcode), so the clock AFTER SINTRAN writes
            //     0 the guard fails and the microcode ticks - ZERO added latency on every activation path.
            // Only when all three say idle do we throttle. Ticking 0 leaves Mpc frozen at the anchor, so
            // the next clock skips too until the divisor lets one keep-alive poll through. A running process
            // (Mpc outside the anchor ranges) is never throttled.
            // NOTE: _activationPending is deliberately NOT part of this guard. It is the C#-servicer-path
            // signal (drained by DrainPendingActivation, which never runs in clock-driven microword mode),
            // so it sticks at 1 after the first activation and would block the skip forever (MEASURED v3:
            // uSkip=0). The X5ACT cell read below is the authoritative, self-clearing gate the microcode
            // itself uses (it re-arms X5ACT to 1 after servicing), so it is what we mirror.
            if (MicrowordIdleSkipEnabled && cpu.State.Stopped == 0
                && MicrowordIdlePollDivisor > 1
                && IsMicrowordIdleAnchor(cpu.State.Mpc))
            {
                MicrowordAnchorHits++;
                bool aflagBusy = MicroReadAFlags() != 0;
                if (aflagBusy) MicrowordNoSkipAflag++;
                // The microcode's own idle test: the X5BEX ex-queue is empty (no queued message). A queued
                // message (incl. the 3RMICV watchdog) makes this false -> no skip -> serviced with zero delay.
                bool queueBusy = !MailboxQueueEmpty();
                if (queueBusy) MicrowordNoSkipX5act++;   // counter name kept; now = "queue not empty" blocks
                if (!aflagBusy && !queueBusy)
                {
                    if ((++_idleClockCounter % MicrowordIdlePollDivisor) != 0)
                    {
                        MicrowordIdleSkipClocks++;
                        return; // skip - the microcode is genuinely idle-polling with nothing pending
                    }
                    // else fall through and run one full keep-alive poll iteration this clock
                }
            }
            try
            {
                for (int i = 0; i < budget; i++)
                {
                    // A MON call / stop parks the CPU (State.Stopped != 0) until a restart clears it.
                    if (cpu.State.Stopped != 0)
                    {
                        // RESUME-AFTER-MON (2026-08-21): the servicer answered the swapper's MON and
                        // applied the restart through the bridge (FUNCV->X1, KFLIP->K, write-back done),
                        // signalling bridge.RestartPending. The resume contract (Nd5000MonServiceLoopTests
                        // 30-35, from the CALLG seg-31 seam) is: clear State.Stopped and keep ticking - the
                        // CPU re-fetches at Regs.P (=L, the return address the MON set). Consume the flag
                        // here (the servicer is bus-owned/READ-ONLY and only sets it). Without this the
                        // octobus lane leaves the swapper parked at its announce forever (the full-boot
                        // symptom: P frozen at 0x08008255, stopped=1, RestartPending=True).
                        if (_microcodeBridge != null && _microcodeBridge.RestartPending)
                        {
                            _microcodeBridge.RestartPending = false;
                            cpu.State.Stopped = 0;

                            // AND PUT Mpc BACK ON THE FETCH WORD (2026-09-07). Clearing Stopped
                            // alone does NOT make the CPU "re-fetch at Regs.P" as the comment
                            // above claimed: the MON call parks from INSIDE the segment-31 CALL's
                            // microcode (CpuND5000UC sets Regs.L/P and State.Stopped = 1 and returns
                            // mid-sequence), so Mpc is still somewhere in the CALL. Ticking from
                            // there resumes the CALL, which re-reads an operand specifier that the
                            // restart never restored, and the microcode rejects it.
                            //
                            // Measured route, on the real B30 store, in SwapperParkOpcodeTests:
                            //   CALL_1 (0o647) -> ILL_OP_SPEC (0o3136) -> DUMMY (0o103)
                            // which is precisely the live START-SWAPPER symptom this method's own
                            // comment describes - "P frozen at 0x08008255, stopped=1" with the
                            // engine parked at Mpc=0o103. With the fetch word restored, the same
                            // bed walks 60 instructions of the real swapper without parking.
                            //
                            // The sibling resume OnStartProcessND5000 (Nd5000CpuProcessBridge)
                            // already does the equivalent - it sets Mpc = IdleAddress alongside
                            // Stopped = 0. This path was the one that did not.
                            cpu.State.Mpc = MicrowordFetchMpc;
                            // fall through to Tick - the CPU now re-fetches at Regs.P
                        }
                        else
                        {
                            // GENUINELY PARKED - AND THIS IS WHY SINTRAN TIMES OUT (2026-09-07).
                            //
                            // Measured in run602 on a valid pack: the extension block ends the run
                            // with X5ACT=0000 and QUEUE NON-EMPTY on the CPU we drive, while the
                            // three idle CPUs still read FFFF. X5ACT is -1 at init, 0 means WORK
                            // PENDING, and the microcode IDLE loop polls it and RE-ARMS it to 1. A
                            // lingering 0 therefore means NOBODY POLLED. SINTRAN answers
                            // "ND-500(0) timeout" to place-domain, nothing is placed, RUN says
                            // NO WELL DEFINED PROGRAM IN MEMORY, and no 3START ever follows.
                            //
                            // The reason is this branch. On the real machine a monitor call does
                            // not leave the CPU stopped: it exits through CALL_END9 -> SET_IDLE ->
                            // the MSG_END answer tail, which jumps to IDLE at 017435/017452 and
                            // polls X5ACT. Our seam instead sets State.Stopped = 1, so the
                            // microcode is NOT in its idle loop - and the C# stand-in servicer is
                            // switched OFF for this lane (ND100Machine.ND5000.cs sets
                            // ServiceMailboxOnClock = false when the microcode runs, to avoid
                            // double-servicing). Both are therefore silent, and the doorbell is a
                            // write into a cell no one reads.
                            //
                            // DrainDoorbells is the hook this was designed for - its own summary
                            // says "one X5ACT idle-poll iteration runs regardless (the microcode
                            // IDLE loop shape) ... wire this as the CPU run thread's park hook".
                            // Calling it HERE is safe against the double-service race the attach
                            // code guards: we are inside the parked branch, so the microcode is by
                            // construction not walking the mailbox at the same time.
                            //
                            // This is a STAND-IN for the microcode's own idle poll, not for
                            // SINTRAN - it answers the mailbox the way the IDLE loop would. It
                            // does NOT answer monitor calls on SINTRAN's behalf.
                            //
                            // NOT the refuted run503 change: that one assigned Mpc = IDLE, which
                            // skips SET_IDLE and dies. Nothing here touches Mpc.
                            DrainDoorbells();
                            break;   // still parked - the CPU itself has nothing to run
                        }
                    }
                    // Measurement (task #55): tally total ticks and idle-poll ticks BEFORE the tick, so
                    // the Mpc read is the address the microcode is about to execute from. Cheap (two adds).
                    MicrowordTickCount++;
                    if (cpu.State.Mpc == MicrowordIdleMpc) MicrowordIdleTickCount++;
                    // Per-Mpc tally (task #55) when armed - names the exact spin addresses in a slow command.
                    var hist = MicrowordMpcHist;
                    if (hist != null) { ushort m = cpu.State.Mpc; if (m < hist.Length) hist[m]++; }
                    cpu.Tick();

                    // ND-500 P-WATCH (2026-09-08). This is the REAL tick loop for the run-thread
                    // config (MicrowordInstructionsPerClock>0, ServiceMailboxOnClock=false); the
                    // adapter's own RunThreadBody is NOT used here, so the watch must live here or it
                    // sees zero G,OOPS boundaries. Fire at the macro-instruction retirement boundary.
                    if ((_microcodeAdapter.MacroPcWatch != null
                         || _microcodeAdapter.MacroPcRangeHi > _microcodeAdapter.MacroPcRangeLo)
                        && cpu.Regs.GoopsFlag != 0)
                    {
                        _microcodeAdapter.MacroPcBoundariesSeen++;
                        uint pnow = cpu.Regs.P;
                        bool hit = _microcodeAdapter.MacroPcWatch != null && _microcodeAdapter.MacroPcWatch.Contains(pnow);
                        if (_microcodeAdapter.MacroPcRangeHi > _microcodeAdapter.MacroPcRangeLo
                            && pnow >= _microcodeAdapter.MacroPcRangeLo && pnow < _microcodeAdapter.MacroPcRangeHi)
                        {
                            _microcodeAdapter.MacroPcRangeHits++;
                            hit = true;
                        }
                        if (hit) _microcodeAdapter.MacroPcWatchHit?.Invoke(pnow);
                    }

                    // ROBUST IDLE-SKIP ENGAGEMENT (task #55, 2026-08-22): the batch-entry guard above only
                    // engages the skip if this clock STARTED at an idle anchor. MEASURED: give-pages spins
                    // the SAME idle loop as status (identical Mpc histogram) yet the skip fired ZERO times
                    // there, because its batch-entries never coincidentally landed on an anchor - so the
                    // microcode ran the full budget every clock, cycling THROUGH the anchors mid-batch and
                    // never freezing. FIX: the moment a tick lands the microcode at an idle anchor with
                    // NOTHING pending, stop the batch HERE. That parks Mpc on the anchor, so the NEXT clock's
                    // batch-entry guard sees it and the divisor skip engages reliably (independent of tick/
                    // clock alignment). The aflag/X5ACT reads run ONLY when at an anchor (≈once per idle
                    // iteration), and only when idle-skip is enabled - so real ACCP work (aflag!=0) never
                    // breaks early and is never fragmented.
                    if (MicrowordIdleSkipEnabled && MicrowordIdlePollDivisor > 1
                        && IsMicrowordIdleAnchor(cpu.State.Mpc)
                        && MicroReadAFlags() == 0
                        && MailboxQueueEmpty())
                    {
                        break; // park at the anchor; next clock's entry guard engages the skip
                    }
                }
                // PLOCK: the microprogram is inside a hardware test-and-set (a read under modus
                // bit 12 with its write still to come). The hardware locks the memory between
                // those two cycles; this host's equivalent is not to hand the clock back to the
                // ND-100 (whose SUNLOCK/TSET share the cell) until the write has landed. Bounded:
                // LOCK_COM1's read-to-write distance is 5 microwords. Without this, run663-665
                // (2026-09-08) lost SINTRAN's SUNLOCK under the microcode's stale write-back and
                // X5SEM stayed 0xFFFF with no owner.
                int plockGuard = 0;
                while (cpu.State.MemoryLockHeld && cpu.State.Stopped == 0 && plockGuard++ < 32)
                {
                    MicrowordTickCount++;
                    cpu.Tick();
                }
                if (cpu.State.MemoryLockHeld)
                {
                    MicrowordPlockOverruns++;
                    cpu.State.MemoryLockHeld = false;
                }
            }
            catch (Exception ex)
            {
                // An unimplemented microword throws. This runs on the machine clock thread, so letting
                // it escape would kill the whole emulator. Capture it (the Mpc names the faulting
                // microword) and stop the CPU so the clock keeps running and the fault is reportable.
                _lastMicrocodeError = ex;
                LastMicrocodeErrorMpc = cpu.State.Mpc;
                cpu.State.Stopped = 1;
                // THE STACK, NOT JUST THE MESSAGE. "IndexOutOfRangeException: Index was outside the
                // bounds of the array" at Mpc 0o15142 (B31, 2026-09-27) names no array; the log line
                // was the only record of the fault and it could not say which memory or table was
                // indexed. One fault per run, so the cost is nothing.
                Log($"MICROWORD FAULT @Mpc=0o{Convert.ToString(cpu.State.Mpc, 8)}: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
            }
        }

        /// <summary>
        /// Hand the station the SAME shared-memory RAM the ND-100 sees as its MPM
        /// window (the 13B-zero-readback lesson: one backing array, two ports).
        /// Also forwards to the attached CPU's Port B (SetMpmMemory) when present.
        /// </summary>
        /// <param name="ram">The MPM RAM object (Port A = ND-100 window).</param>
        /// <param name="startAddress">ND-100 physical byte address of the window start.</param>
        /// <param name="size">Window size in bytes.</param>
        public void AttachSharedMemory(RAM ram, uint startAddress, uint size)
        {
            _mpm.Attach(ram, startAddress, size);

            if (_cpu != null && ram != null)
            {
                _cpu.SetMpmMemory(ram, size);
            }
#if DEBUG_DETAIL
            Log($"MPM attached: start=0x{startAddress:X8} size={size / 1024}KB");
#endif
        }

        /// <summary>
        /// Locate the mailbox structures: header at <paramref name="headerByteAddress"/>
        /// (stride slot 0), this CPU's extension block at header + CPUNO*256 bytes
        /// (1-based CPUNO, stride 200B words [NPL-V 5EXTD] - microcode INIT_ADRP
        /// computes exactly START_MESS + SAMSON_CPU*256 [V]).
        /// </summary>
        /// <summary>
        /// #56 diagnostic: force the mailbox base AND lock it (suppress the 0xFFFF->0 sniff so a
        /// spurious write can't override it). Used by the TPE oracle test to set the known-correct
        /// ext base (0xB90610 on the K pack) from boot while validating the base+timing fix. [2026-08-23]
        /// </summary>
        public void ForceMailboxBaseLocked(uint headerByteAddress, int cpuNumber)
        {
            ConfigureMailbox(headerByteAddress, cpuNumber);
            _mailboxSelfDiscovered = true;   // suppress the fallback sniff self-discovery
            _mailboxFromControlStore = true; // treat the base as authoritative (no override)
            _mailboxBaseForcedLock = true;   // and block ENKICK's ConfigureMailboxFromControlStore recompute
        }

        // #56: set by ForceMailboxBaseLocked. While set, ConfigureMailboxFromControlStore is a no-op so the
        // ENKICK-time START_MESS recompute (header + cpu*256) cannot clobber the diagnostically forced base.
        // The CS formula does NOT reproduce SINTRAN's real ext offset on the K pack (ext = 0xB90610, i.e.
        // START_MESS-mapped 0xB90000 + 0x610, and 0x610 is not cpu*256) - so for the base+timing isolation
        // test we must hold the known-correct base against that recompute. [#56 2026-08-23]
        private bool _mailboxBaseForcedLock;

        public void ConfigureMailbox(uint headerByteAddress, int cpuNumber = 1)
        {
            _mailboxHeaderBase = headerByteAddress;
            _cpuNumber = cpuNumber;
            _extBlockBase = headerByteAddress + (uint)(cpuNumber * 256);
#if DEBUG_DETAIL
            Log($"Mailbox configured: header=0x{headerByteAddress:X8} cpu={cpuNumber} extBlock=0x{_extBlockBase:X8}");
#endif
        }

        // Set once the mailbox base has been taken from the loaded control store (START_MESS). While
        // set, OnMpmActivationWrite triggers directly on the X5ACT write and the 0xFFFF->0 sniff /
        // self-discovery is suppressed. See ConfigureMailboxFromControlStore + reg §2.1e.
        private bool _mailboxFromControlStore;

        /// <summary>
        /// When true, the octobus card's Clock() tick drives DrainDoorbells() - i.e. it stands in for
        /// the ND-5000 microcode's free-running IDLE poll loop (IDLE_1 reads X5ACT; on X5ACT==0 walk
        /// the ex-queue and answer). The real poll runs on the SAMSON CPU's run thread
        /// (CpuND500.OnRunThreadPark -> DrainDoorbells); set this ONLY when the CPU run thread is NOT
        /// running (the diagnostic harness parks it, Task #12), so the poll still happens. With a live
        /// run thread this stays false to avoid double-servicing/racing the X5ACT poll. [reg §2.1e]
        /// </summary>
        public bool ServiceMailboxOnClock { get; set; }

        /// <summary>
        /// ACTUAL-CORRECT-WAY mailbox base [reg §2.1e, Q-OCT-22 resolved 2026-07-21, live CS dump].
        /// The ND-5000 microcode learns the mailbox location from START_MESS (control-store page-0
        /// word 026), which SINTRAN PATCHES with the real MPM window offset before the ACCP burns the
        /// store (ND-05.017.01:3961). Our servicer replaces the microcode, so it reads the SAME loaded
        /// control store - no resident read, no MMU translation, no 0xFFFF->0 sniff:
        ///   START_MESS = LARG of word 026, halfwords 6 AND 7 - 32 bits (e.g. 0x00008800)
        ///   SAMSON_CPU = LARG of word 025, halfwords 6 AND 7 - this CPU's number (e.g. 0x00000001)
        ///   header  = mpmStart + START_MESS         (e.g. 0x428800)
        ///   extblock= header + SAMSON_CPU*256       (INIT_ADRP: START_MESS + SAMSON_CPU*256)
        ///   X5ACT   = extblock + 0x0A               (X5BEX = extblock + 0)
        /// Call after CS-load (the LCS0/CMWWC writes have filled _controlStore). No-op until START_MESS
        /// is non-zero (i.e. the CS is loaded and patched). Halfword-7 indexing matches the version read
        /// in SendMicroprogramModelReport.
        /// </summary>
        private void ConfigureMailboxFromControlStore()
        {
            if (_mailboxBaseForcedLock)
                return; // #56: a diagnostic force holds the base; don't let the CS recompute clobber it
            if (!HaveControlStore)
                return;
            // 026 octal = 0x16, 025 octal = 0x15. START_MESS/SAMSON_CPU are LARG constants, and
            // Microword.Larg is a 32-BIT field (bits 31-0 = halfwords 6+7), NOT a single halfword.
            // SINTRAN patches START_MESS with the real MPM-window OFFSET, which can exceed 0xFFFF (e.g.
            // the SINTRAN-K pack places the 5MPM mailbox at window offset 0x770xxx). Reading only
            // halfword 7 TRUNCATED that to the low 16 bits -> a wrong mailbox base (the microcode then
            // polled the wrong cell, the 3RMICV watchdog went unanswered, SEMICS reserve failed with
            // N5TIMOUT - task #56). Read the full 32-bit LARG. For the common unpatched value (0x2000)
            // hf6 is 0, so the base is UNCHANGED for the normal boot. [#56 START_MESS 32-bit 2026-08-22]
            uint startMess = ((uint)ReadCsHalfword(0x16, 6) << 16) | ReadCsHalfword(0x16, 7);
            uint samsonCpu = ((uint)ReadCsHalfword(0x15, 6) << 16) | ReadCsHalfword(0x15, 7);
            if (startMess == 0)
                return; // CS not loaded/patched yet - leave the base as-is
            int cpu = samsonCpu != 0 ? (int)samsonCpu : _cpuNumber; // SAMSON_CPU is this CPU's ext-block index
            uint header = _mpm.Start + startMess;                // START_MESS is a window BYTE offset
            // Guard: the whole ext block must lie inside the window.
            uint ext = header + (uint)(cpu * 256);
            if (header < _mpm.Start || ext + 16 >= _mpm.Start + _mpm.Size)
            {
                Log($"START_MESS mailbox base out of window: START_MESS=0x{startMess:X4} header=0x{header:X8} - ignored");
                return;
            }
            ConfigureMailbox(header, cpu);
            _mailboxFromControlStore = true;
            _mailboxSelfDiscovered = true; // suppress the sniff; the CS base is authoritative
            Log($"Mailbox from control store: START_MESS=0x{startMess:X4} SAMSON_CPU={samsonCpu} " +
                $"-> header=0x{header:X8} extBlock=0x{_extBlockBase:X8} X5ACT=0x{_extBlockBase + 0x0A:X8}");

            // The OTHER two patched cells, by exactly the same mechanism as START_MESS.
            // CARVED from MICRO-5800-B30.LABE + the raw words 2026-07-27:
            //   OFFSET  = control-store word 0o20, read by GET_CNTXT (0o13372), CNTXTLOAD
            //             (0o14746), 0o14672 and 0o16264
            //   PSTBASE = control-store word 0o21, read by 0o14567
            // The microcode does not COMPUTE either address: those readers JUMP TO the cell
            // (their ABS_ADDR is literally 0o20 / 0o21) and execute it as an ALU,A/LARG word,
            // so the cell's LARG constant lands on the bus. SINTRAN patches the constants in
            // when it loads the control store - ND-05.017.01 Appendix A.1 says so for OFFSET:
            // "A pointer to the start of the context block is patched in location OFFSET
            // (address 20) in the microprogram when loading the control store."
            // Shipped (unpatched) values in MICRO-5800-B30.DATA are 0o20 = 0x800, 0o21 = 0x02.
            //
            // Logged, not yet consumed: this is the authoritative source for the context-block
            // address and the physical-segment-table base, both of which the emulator currently
            // synthesises instead of reading. See ND-05.009.4 section 4.3 for the PST entry
            // format (2 access bits + 30-bit page number; a ZERO entry is a page fault).
            ushort offsetCell = ReadCsHalfword(0x10, 7);   // 0o20
            ushort pstBaseCell = ReadCsHalfword(0x11, 7);  // 0o21
            Log($"Patched CS cells: OFFSET(0o20)=0x{offsetCell:X4} (context-block pointer) " +
                $"PSTBASE(0o21)=0x{pstBaseCell:X4} (physical segment table base)");
        }

        /// <summary>
        /// Performs the part of the microprogram's start-up init that establishes the memory
        /// management pointers: loads PSTP (physical segment table pointer) from the patched
        /// control-store cell PSTBASE (0o21).
        /// </summary>
        /// <remarks>
        /// <para><b>The real chain, carved and cross-checked</b></para>
        /// <list type="number">
        /// <item><description>
        /// SINTRAN patches control-store cell PSTBASE (0o21) while loading the control store -
        /// the same mechanism it uses for START_MESS (0o26) and OFFSET (0o20), the latter
        /// documented in ND-05.017.01 Appendix A.1 ("A pointer to the start of the context block
        /// is patched in location OFFSET (address 20) in the microprogram when loading the
        /// control store").
        /// </description></item>
        /// <item><description>
        /// At start-up the microcode reads the cell - the reader at 0o14567 has ABS_ADDR = 0o21,
        /// i.e. it JUMPS TO the cell and executes it as an ALU,A/LARG word so the constant lands
        /// on the bus - and loads the MMS register PSTP.
        /// </description></item>
        /// <item><description>
        /// The MMU then walks the table at PSTP. ND-05.020.01 section 6.6: PSTP is MMS register
        /// 0, and "This register, shifted 11 places to the left, points to the start of the
        /// Physical Segment Table" - so the register holds a PAGE number and the byte address is
        /// page &lt;&lt; 11.
        /// </description></item>
        /// </list>
        /// <para><b>Why the shift is not a guess</b></para>
        /// On a live SINTRAN III L the monitor's MEMORY-CONFIGURATION reported the physical
        /// segment table at ND-500 page 164B = 116, and 116 &lt;&lt; 11 = 0x3A000. Three
        /// independent sources - the carved cell, the manual's shift rule, and the monitor's own
        /// display - agree.
        /// <para><b>Why here</b></para>
        /// This is microcode start-up work, so it belongs at the command that starts the
        /// microprogram, not at translation time and not in a test. Our servicer stands in for
        /// the microcode, which is the same reasoning
        /// <see cref="ConfigureMailboxFromControlStore"/> already uses to read START_MESS and
        /// SAMSON_CPU out of the loaded control store.
        /// <para><b>Scope</b></para>
        /// ND-5000 only. The cell index 0o21 is carved from the MICRO-5800-B30 image; the ND500
        /// ND-500 runs a different, 144-bit microcode for which no binary exists in the trees, so
        /// nothing here may be assumed to hold for the 3022 lane.
        /// </remarks>
        /// <summary>
        /// PSTP as last loaded from the patched control-store cell at microprogram start, or 0 if
        /// the cell was still unpatched. Diagnostic: a run where the MMU falls back to the
        /// emulator-built table and one where it walks SINTRAN's real table are otherwise
        /// indistinguishable from outside.
        /// </summary>
        public uint LoadedPstp { get; private set; }

        /// <summary>
        /// Start of the context (register) block area as last read from the patched control-store
        /// cell OFFSET (0o20) at microprogram start, or 0 if the cell was still unpatched.
        /// </summary>
        public uint LoadedContextBlockBase { get; private set; }

        /// <summary>
        /// Reads the 32-bit LARG constant out of a control-store word.
        /// </summary>
        /// <param name="csWord">Control-store word index.</param>
        /// <returns>The LARG constant, or 0 if the store is not loaded.</returns>
        /// <remarks>
        /// The 128-bit microword is stored as 8 halfwords: hi = halfwords 0-3, lo = 4-7. LARG is
        /// the low 32 bits of lo, i.e. halfwords 6 and 7. Anything reading only halfword 7 is
        /// truncating, and will silently return a wrong-but-plausible value for any constant
        /// above 0xFFFF.
        /// </remarks>
        private uint ReadControlStoreLarg(int csWord)
        {
            if (!HaveControlStore)
            {
                return 0;
            }
            return ((uint)ReadCsHalfword((uint)csWord, 6) << 16) | ReadCsHalfword((uint)csWord, 7);
        }

        private void LoadMmsPointersFromControlStore()
        {
            // MEASURED 2026-09-07 (run612 vs run613, pack DOMS-CSFIX-FOMD8): this used to return
            // when _cpu was null, and on the MICROWORD round _cpu IS null - AttachMicrocodeCpu
            // never calls AttachCpu (only AttachRealCpu does). So on that round LoadedPstp,
            // LoadedContextBlockBase and the servicer's ContextBlockAreaBase all stayed 0 for the
            // whole run, while the very same patched cells read 0o20=0x0002A000 / 0o21=0x0074 at
            // the end of the run. The harness state line then printed PSTP=0 CTXBASE=0, the
            // context-block-area writer report declared itself blind ("CTXBASE IS ZERO - the cell
            // was never patched"), and the C# stand-in start resolved its diagnostic startCtx to
            // the 0x800 placeholder (0x900) instead of 0x2A100 - three instruments lying in
            // unison about one null reference. The microcode itself reads the cells natively and
            // was never affected; only the C# side was blind.
            //
            // The register write below is the only thing that needs a CPU. The bookkeeping does
            // not, so it now happens whenever a control store is readable.
            if (!HaveControlStore)
            {
                return;
            }

            // LARG is a 32-BIT constant and occupies halfwords 6 AND 7 of the 128-bit word
            // (hi = halfwords 0-3, lo = 4-7; LARG is the low 32 bits of lo). Reading only
            // halfword 7, the way ConfigureMailboxFromControlStore does for START_MESS, works
            // there ONLY because START_MESS happens to fit in 16 bits.
            //
            // MEASURED 2026-07-27: it does NOT hold for OFFSET. That cell carries a byte address
            // - 0x2A000 on this machine - so a halfword-7 read returns 0xA000, a plausible-looking
            // but wrong value. Feeding that on as the context-block base made the servicer take
            // the 23B start with a garbage context and the run died. Read the full 32 bits.
            // THE TWO CELLS ARE INDEPENDENT - DO NOT RETURN ON THE FIRST ONE.
            //
            // This used to `return` when PSTBASE (0o21) read zero, which skipped the OFFSET
            // (0o20) read below entirely. SINTRAN patches the two cells separately, so a store
            // where 0o21 is not yet patched but 0o20 IS left LoadedContextBlockBase and the
            // servicer's ContextBlockAreaBase at zero with nothing saying why - and a zero
            // context-block area makes every SAMSON start resolve to the wrong 256-byte slot.
            // That is the same blindness the comment above describes paying for via the null
            // _cpu, reached by a second route: one guard skipping an unrelated read. Each cell
            // is now guarded on its own, and each says so when it is unpatched.
            uint pstBasePage = ReadControlStoreLarg(0x11);   // 0o21
            uint pstpBytes = 0;
            if (pstBasePage == 0)
            {
                Log("Microprogram start: PSTBASE (0o21) is zero - control store not patched yet, "
                    + "leaving PSTP unset (MMU keeps its emulator-built table)");
            }
            else
            {
                pstpBytes = pstBasePage << 11;   // ND-05.020.01 section 6.6: page -> byte
                // Functional CpuND500 only: it needs PSTP handed to it. The microword CpuND5000UC
                // (no _cpu here) reads PSTBASE from the cell itself, exactly like the real machine.
                _cpu?.WriteRegister(IND500Cpu.ND500Register.PSTP, pstpBytes);
                LoadedPstp = pstpBytes;
            }

            // The sibling cell: OFFSET (0o20) carries the start of the context (register) block
            // area, read by GET_CNTXT (0o13372) and CNTXTLOAD (0o14746) the same jump-to-the-cell
            // way. ND-05.017.01 Appendix A.1 names it outright. Unlike PSTBASE this one is a
            // BYTE address already - the appendix's formula
            //     Start_Of_Register_Block + 400B + Process_No*400B
            // adds byte offsets to it - so no shift here. The servicer, standing in for the
            // microcode, uses it to locate the process context block on a SAMSON start.
            uint offsetCell = ReadControlStoreLarg(0x10);   // 0o20
            if (offsetCell != 0)
            {
                LoadedContextBlockBase = offsetCell;
                _servicer.ContextBlockAreaBase = offsetCell;
                Log($"Microprogram start: context block area := 0x{offsetCell:X8} from patched "
                    + $"CS cell OFFSET(0o20)");
            }
            if (pstBasePage != 0)
            {
                Log($"Microprogram start: PSTP := 0x{pstpBytes:X8} from patched CS cell "
                    + $"PSTBASE(0o21)=0x{pstBasePage:X4} (ND-500 page {Numeric.Num2Str(pstBasePage)})");
            }
        }

        /// <summary>
        /// Task #16: source the 3RMICV reply fields (MicroVersion, CpuParameter) from the LOADED
        /// control store instead of the servicer's constructor defaults, so a different image is
        /// reported faithfully rather than as a hardcoded 5800.
        /// <para>
        /// The microcode's <c>CPU_READ</c> (@017130) composes both at INIT:
        ///   - <b>version</b> = control-store <b>word 1</b> (LARG), last halfword - answered by
        ///     <c>MSG_VERSRD</c> (@015331) verbatim. Read directly (0x2E9A for 5800-B30). [V]
        ///   - <b>CPUPAR</b> = a PER-MODEL constant selected by the word-7 model byte (e.g.
        ///     <c>CPUMOD08 @017243 SARG=001741B</c> for model 8), stored to <c>srf[0o2015]</c> and
        ///     returned by 3RMICV. It is NOT a raw control-store cell, so it is looked up from the
        ///     word-7 model byte. [V for model 8; other packed bytes [OPEN] - see TryCpuParForModelByte]
        /// </para>
        /// Precedence: operator config (Task #9, the *Explicit flags) wins; otherwise CS-derived; a
        /// model byte we cannot map leaves the existing CpuParameter (constructor default) untouched.
        /// </summary>
        private void DeriveCpuIdentityFromControlStore()
        {
            if (!HaveControlStore || _servicer == null)
                return;

            // word 1 = LARG version halfword; word 7 = CPUMODEL packed byte (type<<4 | digit).
            ushort version = ReadCsHalfword(1, 7);
            byte modelByte = (byte)(ReadCsHalfword(7, 7) & 0xFF);

            // MicroVersion: direct, verified read. Skip on a zero (unloaded/unpatched) store, and
            // never override an operator-set value.
            if (!_servicer.MicroVersionExplicit)
            {
                if (version != 0)
                {
                    _servicer.MicroVersion = version;
                    Log($"3RMICV MicroVersion := 0x{version:X4} from control-store word 1 (LARG)");
                }
                else
                {
                    Log("3RMICV MicroVersion: control-store word 1 is 0 (store not loaded/patched) - "
                        + $"keeping default 0x{_servicer.MicroVersion:X4}");
                }
            }

            // CpuParameter: the model word this ACCP answers to the microprogram's AIB command 3.
            if (!_servicer.CpuParameterExplicit)
            {
                if (TryCpuParForModelByte(CpuTypeAndModel, modelByte, out ushort cpupar))
                {
                    _servicer.CpuParameter = cpupar;
                    Log($"3RMICV CpuParameter := 0x{cpupar:X4} (ACCP command-3 model answer; control-store "
                        + $"model byte 0x{modelByte:X2})");
                }
                else
                {
                    // Neither the station nor the store names a model: keep the current value and say so.
                    Log($"3RMICV CpuParameter: no ACCP model and control-store model byte 0 - keeping "
                        + $"current 0x{_servicer.CpuParameter:X4}");
                }
            }
        }

        /// <summary>
        /// The CPU parameter 3RMICV returns: the model word the ACCP answers to the microprogram's
        /// AIB command 3. Read off the B30 listing (<c>MICRO-5800-B30.md</c>):
        /// <list type="bullet">
        ///   <item><description><c>CPU_READ</c> @017132 sends AIB command 3 (SC11 = BM01+1) and
        ///   @017136 reads the answer from AOB into SC13.</description></item>
        ///   <item><description>@017137 writes SC13 (halfword) through RF1, which the call at @017133
        ///   pointed at <c>srf[0o2015]</c> (<c>ADR_CPUPAR</c> @017364). No other word writes that
        ///   cell.</description></item>
        ///   <item><description><c>MSG_VERSRD</c> @015330-015334 returns <c>srf[0o2015]</c> as the
        ///   second 3RMICV halfword.</description></item>
        ///   <item><description><c>CPUMOD08</c> @017244 then requires the answer to be exactly 070B
        ///   (and <c>CPUMOD04/05/07</c> 044B/045B/047B), or the CPU is reported unavailable.</description></item>
        /// </list>
        /// So on a machine that comes up the value is the packed model byte (type &lt;&lt; 4 | model),
        /// 0x0038 for an ND-5800. The value this method used to return, 0x03E1 (001741B), is the SARG
        /// of <c>CPUMOD08</c> @017243, which <c>CPUSAVE</c> @017252-017253 writes to
        /// <c>srf[0o2014]</c> (<c>ADR_MODMASK</c>), not to <c>srf[0o2015]</c>. SINTRAN's GETCP
        /// (MON 60 function 170B) hands the parameter out, and the NUCLEUS server refuses any model
        /// digit other than 2, 4, 5, 7 or 10B with error 101035B "Not correct hardware
        /// configuration" - which 0x03E1 (digit 1) triggered, so Backup Manager could not use a
        /// streamer on an ND-5000 (nd100x BUGS.md P2).
        /// <para>
        /// The station's own command-3 answer (<see cref="CpuTypeAndModel"/>) wins when it is set,
        /// because that is what the microcode reads. When it is 0 (not configured) the control
        /// store's word-7 byte stands in for it - the same byte the station reports as the model
        /// everywhere else. That fallback cannot express <c>CPUMOD02</c> @017164-017173, which lets a
        /// 5200 microprogram (byte 022B) run on a machine whose ACCP reports another model; configure
        /// <see cref="CpuTypeAndModel"/> for that case.
        /// </para>
        /// </summary>
        /// <param name="accpModel">The station's command-3 answer, 0 when not configured.</param>
        /// <param name="modelByte">The control store's word-7 packed model byte, 0 when not loaded.</param>
        /// <param name="cpupar">The CPU parameter, or 0 when neither source names a model.</param>
        /// <returns>True when a value was found.</returns>
        internal static bool TryCpuParForModelByte(ushort accpModel, byte modelByte, out ushort cpupar)
        {
            cpupar = accpModel != 0 ? accpModel : modelByte;
            return cpupar != 0;
        }

        // ── X5ACT activation self-discovery (octobus idle-wakeup, no kick) ──
        // The mailbox offset INSIDE the MPM window is dynamically allocated by SINTRAN
        // (5FPMAILBOX via 5GBUFF at INZ500) and is NOT operator-configurable - the
        // memory-config only fixes the WINDOW base (ADRZERO = 0x420000), not the mailbox
        // offset [V CARVE-ANSWER-OCTOBUS-MAILBOX-ACTIVATION-2026-07-19, memory-config
        // follow-up]. So we cannot precompute the mailbox base; we LEARN it from SINTRAN's
        // own activation write and use the SAME write to trigger the servicer.
        private bool _mailboxSelfDiscovered;   // latched once we accept an X5ACT location this boot
        // DIAGNOSTIC: every halfword-to-zero candidate (addr, wasMinusOne) in the window,
        // so the boot harness can confirm which address is really X5ACT from the trace.
        private readonly System.Collections.Generic.List<(uint Addr, bool WasMinusOne)> _activationCandidates
            = new System.Collections.Generic.List<(uint, bool)>();
        // #56 latch-on-REPEAT self-discovery (2026-08-23): per-address count of genuine 0xFFFF->0
        // writes. The REAL X5ACT doorbell TOGGLES -1->0 repeatedly (measured: SINTRAN's live cell
        // fired 271x in one SEMICS run) whereas a spurious 0xFFFF->0 (e.g. the known 0x800000 trap)
        // fires ONCE. So latching the address seen 0xFFFF->0 >= a small threshold, instead of the
        // FIRST one, robustly picks the live mailbox without any base guess. Env-gated (opt-in) so
        // the default first-latch behaviour other harnesses rely on is unchanged.
        private readonly System.Collections.Generic.Dictionary<uint, int> _x5actMinusOneCount
            = new System.Collections.Generic.Dictionary<uint, int>();

        /// <summary>DIAGNOSTIC: snapshot the observed X5ACT-candidate zero-writes (in order).</summary>
        public System.Collections.Generic.List<(uint Addr, bool WasMinusOne)> SnapshotActivationCandidates()
        {
            lock (_mpm.SyncRoot)
                return new System.Collections.Generic.List<(uint, bool)>(_activationCandidates);
        }

        /// <summary>DIAGNOSTIC: drop all recorded X5ACT-candidate zero-writes. Used by a boot harness to
        /// reset the (capped) capture AFTER boot so the ND-500-command-phase writes - notably the real
        /// post-STARTMIC X5ACT activation - are captured fresh instead of being crowded out by the
        /// thousands of zero-writes the boot itself makes.</summary>
        public void ClearActivationCandidates()
        {
            lock (_mpm.SyncRoot)
                _activationCandidates.Clear();
        }

        /// <summary>DIAGNOSTIC: the 8 halfwords of control-store microword <paramref name="microword"/>
        /// AS LOADED (filled by the LCS0/CMWWC writes during CS-load). Lets the harness read the page-0
        /// system-parameter words SINTRAN patches before the ACCP burns the CS - notably SAMSON_CPU
        /// (word 025) and START_MESS (word 026) - the way the real microcode reads its own store.
        /// Returns null if no CS is loaded yet.</summary>
        public ushort[]? ControlStoreWord(int microword)
        {
            if (!HaveControlStore || microword < 0)
                return null;
            var w = new ushort[8];
            for (int i = 0; i < 8; i++)
            {
                w[i] = ReadCsHalfword((uint)microword, (uint)i);
            }
            return w;
        }

        /// <summary>
        /// Called from the ND-100 memory write path (NDBusOctobus.NotifyMpmZeroWrite) when a
        /// halfword in the MPM window just became 0. This is how SINTRAN activates a parked
        /// ND-5000 over the octobus: it writes the per-CPU X5ACT flag (ext-block word 5 =
        /// byte offset 10, init 0xFFFF) to 0 - the ACT51/XACTRDY path, NOT a kick, so no
        /// doorbell frame is ever sent [V CARVE-ANSWER-OCTOBUS-MAILBOX-ACTIVATION-2026-07-19].
        /// We use this same write to SELF-DISCOVER the (dynamically allocated) mailbox base
        /// and then wake the servicer so it walks the X5BEX chain and answers the pre-CS-load
        /// 3RMICV version read that otherwise times out as "Wrong microprogram".
        /// </summary>
        /// <param name="byteAddress">ND-100 physical byte address of the halfword written to 0.</param>
        /// <param name="wasMinusOne">true if BOTH bytes were 0xFF before the write (a real 0xFFFF-&gt;0).</param>
        public void OnMpmActivationWrite(uint byteAddress, bool wasMinusOne)
        {
            // Only a zero-write inside our own MPM window can be a mailbox flag.
            if (!_mpm.ContainsWord(byteAddress))
                return;

            lock (_mpm.SyncRoot)
            {
                if (_activationCandidates.Count < 4096)
                    _activationCandidates.Add((byteAddress, wasMinusOne));
            }

            // Is this write to OUR (already-known) X5ACT cell = ext block + word 5 (byte +0x0A)?
            bool ourX5act = _extBlockBase != 0 && byteAddress == _extBlockBase + 5 * 2;

            // PREFERRED PATH [reg §2.1e, Q-OCT-22 resolved 2026-07-21]: when the mailbox base is KNOWN
            // from the loaded control store (START_MESS, word 026, patched by SINTRAN), the ACT51 write
            // of 0 to our X5ACT cell IS the activation - trigger on it directly, no 0xFFFF->0 sniff.
            // The sniff latches noise (e.g. a spurious 0xFFFF->0 at 0x800000 whose ext-block is all-zero);
            // the CS-derived base is authoritative.
            if (_mailboxFromControlStore)
            {
                if (!ourX5act)
                    return;                       // some other zero-write in the window, not our X5ACT
                // fall through and wake the servicer
            }
            else
            {
                // FALLBACK (no CS base available): the 0xFFFF -> 0 transition is the only X5ACT signature.
                if (!wasMinusOne)
                    return;
                if (!ourX5act)
                {
                    // Latch onto the FIRST plausible X5ACT for this boot.
                    if (_mailboxSelfDiscovered)
                        return;
                    // SELF-DISCOVER: X5ACT = extBlock + 10; the global header sits CPUNO*256 bytes
                    // BELOW the ext block (INIT_ADRP: ext = header + SAMSON_CPU*256 [V]).
                    uint extBlock = byteAddress - 5 * 2;
                    uint header = extBlock - (uint)(_cpuNumber * 256);
                    // Sanity: header + whole ext block must lie inside the window.
                    if (header < _mpm.Start ||
                        header + (uint)(_cpuNumber * 256) + 16 >= _mpm.Start + _mpm.Size)
                        return; // implausible geometry - some other -1 cell, not the ext block
                    // #56 (config key octobus_sniff_require_init): REJECT a spurious 0xFFFF->0 whose ext block is all-zero, so the
                    // sniff waits for and latches SINTRAN's REAL, XMSINIT-initialised mailbox instead of
                    // an isolated cell (the known "spurious 0x800000, all-zero ext-block" trap, comment
                    // above). XMSINIT sets X5CPU(ext+8) and X5PRO(ext+0x0C); the spurious cell's are 0.
                    // Not latching + not setting _mailboxSelfDiscovered lets a later real write win.
                    if (SniffRequireInit)
                    {
                        uint x5cpu = ReadNd100Word(extBlock + 0x08);
                        uint x5pro = ReadNd100Word(extBlock + 0x0C);
                        if (x5cpu == 0 && x5pro == 0)
                            return; // uninitialised ext block - not the real mailbox yet
                    }
                    // #56 latch-on-REPEAT (config key octobus_sniff_repeat=N, default off): wait until THIS
                    // address has toggled 0xFFFF->0 at least N times before latching. Not latching + not
                    // setting _mailboxSelfDiscovered lets a later candidate win instead of the first
                    // one-shot (the 0x800000 -> base 0x7FFFF6 trap). [#56 2026-08-23]
                    //
                    // CORRECTION 2026-08-26 - THE PREMISE OF THIS SETTING IS WRONG, and it is left
                    // here only because deliberately suppressing self-discovery is still useful.
                    // This comment used to read "the real X5ACT doorbell repeats (watchdog); a
                    // spurious 0xFFFF->0 fires once". That was reasoning about what a watchdog
                    // ought to do, not an observation - the session that wrote it confirmed it has
                    // no capture of a repeating transition.
                    //
                    // What the microcode actually does, byte-verified in
                    // docs\ND5000-ND100-MESSAGE-PROCESSING-REFERENCE-2026-08-23.md: XMSINIT sets
                    // X5ACT to -1; SINTRAN wakes an idle CPU with a single X5ACT := 0 (ACT51, one
                    // STZTX); and the microcode RE-ARMS X5ACT BY WRITING 1, NOT -1 - microword
                    // 0o24722's literal 1 at IDLE_2, which runs BEFORE the message is consumed.
                    //
                    // So the genuine doorbell produces exactly ONE 0xFFFF->0 transition per
                    // XMSINIT. Every later ring is 1->0 and never reaches this counter. A threshold
                    // of 2 or more therefore cannot be met by the genuine cell, and the sniff will
                    // simply never latch - the CPU sits looking idle with nothing reported.
                    // SetConfigValue warns when such a threshold is set.
                    int repThresh = SniffRepeatThreshold;
                    if (repThresh > 1)
                    {
                        int seen = _x5actMinusOneCount.TryGetValue(byteAddress, out int sc) ? sc + 1 : 1;
                        _x5actMinusOneCount[byteAddress] = seen;
                        if (seen < repThresh)
                            return; // not yet proven a repeating doorbell - wait for more toggles
                    }
                    ConfigureMailbox(header, _cpuNumber);
                    _mailboxSelfDiscovered = true;
                    Log($"X5ACT self-discovery (fallback): write 0x{byteAddress:X8} -> extBlock=0x{extBlock:X8} " +
                        $"header=0x{header:X8} (cpu {_cpuNumber})");
                }
            }

            // Wake the servicer for the just-activated mailbox. We are ON THE ND-100 MEMORY
            // WRITE PATH here, so we must ONLY SIGNAL - never do mailbox work inline. A
            // threaded consumer (MailboxDoorbell subscribed) gets the signal and walks on the
            // CPU thread. Without a subscriber we set a pending flag for a later SAFE drain
            // (DrainPendingActivation) - calling DrainDoorbells() synchronously here is a
            // RE-ENTRANCY HAZARD: the servicer can write the shared window, which re-enters
            // this very hook and stack-overflows the process. [fix 2026-07-19]
            if (MailboxDoorbell != null)
                MailboxDoorbell.Invoke();
            else
                System.Threading.Interlocked.Exchange(ref _activationPending, 1);
        }

        // Set by OnMpmActivationWrite in inline/no-thread mode; drained at a safe point (not
        // from the memory-write path) by DrainPendingActivation().
        private int _activationPending;

        /// <summary>
        /// SAFE drain point for an inline (no run-thread) consumer: if OnMpmActivationWrite
        /// flagged an activation, walk the mailbox now. Call this from the harness/idle loop -
        /// NEVER from inside a memory write. Returns true if a message was serviced.
        /// </summary>
        public bool DrainPendingActivation()
        {
            if (System.Threading.Interlocked.Exchange(ref _activationPending, 0) == 1)
                return DrainDoorbells();
            return false;
        }

        /// <summary>
        /// One IDLE-poll iteration, exactly the microcode's IDLE_1/IDLE_2/ACTIVATE1
        /// sequence [V pseudocode §3.1a]: read the X5ACT halfword (extension block
        /// word 5); -1/nonzero = nothing pending, return; 0 = work pending: re-arm
        /// to 1 BEFORE consuming (IDLE_2 writes 1), then walk the X5BEX chain.
        /// R1's CPU thread calls this in its idle loop at full speed.
        /// </summary>
        /// <returns>true when at least one message was serviced.</returns>
        // DIAGNOSTIC counters/state for the mailbox-walk debug (harness reads these).
        public int DbgServicePolls;      // ServiceMailbox() calls with a configured base
        public int DbgServiceActive;     // times x5act==0 (activation) was seen
        public string DbgLastWalk = "";  // last WalkQueue decode (bex + both address interpretations)
        // PER-DOORBELL history: one entry per X5ACT:=0 activation, captured AT DOORBELL TIME (not the
        // end-of-run snapshot). This answers whether SINTRAN's RSTAT message is present (N5STA=1) at
        // the walked node when the doorbell fires and gets freed before the snapshot, or is posted at a
        // different node/layout than X5BEX points to. Capped so a runaway poll can't grow it. [diag 2026-07-21]
        private readonly System.Collections.Generic.List<string> _dbgWalks
            = new System.Collections.Generic.List<string>();
        public System.Collections.Generic.List<string> SnapshotDoorbellWalks()
        {
            lock (_mpm.SyncRoot)
                return new System.Collections.Generic.List<string>(_dbgWalks);
        }

        public bool ServiceMailbox()
        {
            if (!_mpm.IsConfigured || _extBlockBase == 0)
                return false;

            DbgServicePolls++;
            ushort x5act = ReadNd100Word(_extBlockBase + 5 * 2);
            if (x5act != 0)
                return false; // -1 idle / 1 re-armed: nothing pending [NPL-V protocol]

            DbgServiceActive++;
            WriteNd100Word(_extBlockBase + 5 * 2, 1); // re-arm (IDLE_2 writes 1 [V])
            return WalkQueue();
        }

        // Per-CPU extension-block BYTE offsets. Word offsets are the L07 symbols
        // (SINTRAN/NPL-SOURCE/SYMBOLS/L07/N500-SYMBOLS.SYMB.TXT): X5CPU=4, X5ACT=5,
        // X5PRO=6, X5CLR=0o10, X5CCL=0o11 - words, so byte offset = word * 2.
        private const uint X5ProByteOffset = 6 * 2;   // 0x0C

        /// <summary>What <see cref="WriteCurrentProcess"/> last wrote, so the idle poll does not
        /// store the same -1 a thousand times a second. int.MinValue = nothing written yet.</summary>
        private int _lastX5Pro = int.MinValue;

        /// <summary>The process number last written to X5PRO, -1 for idle, or
        /// int.MinValue when nothing has been written yet.</summary>
        public int CurrentProcess => _lastX5Pro;

        /// <summary>
        /// X5PRO := the process this CPU is executing, or -1. See
        /// <see cref="IServicerHost.WriteCurrentProcess"/> for what the microprogram writes and
        /// what SINTRAN reads it for. Nothing is written before the extension block is known.
        /// </summary>
        /// <summary>See <see cref="IServicerHost.RequestQueueWalk"/>: the next
        /// <see cref="DrainDoorbells"/> walks the queue, exactly as after a kick.</summary>
        public void RequestQueueWalk()
        {
            System.Threading.Interlocked.Exchange(ref _kickDoorbellPending, 1);
        }

        public void WriteCurrentProcess(int processNumber)
        {
            if (_extBlockBase == 0)
                return;
            int value = processNumber < 0 ? -1 : processNumber;
            if (value == _lastX5Pro)
                return;
            _lastX5Pro = value;
            WriteNd100Word(_extBlockBase + X5ProByteOffset, value < 0 ? (ushort)0xFFFF : (ushort)value);
        }
        private const uint X5ClrByteOffset = 8 * 2;   // 0x10  (word 0o10)
        private const uint X5CclByteOffset = 9 * 2;   // 0x12  (word 0o11)

        /// <summary>
        /// CLRKICK (kick 3) -> the microcode's <c>OCB_KICK03</c> (CS 0o25522): execute the
        /// clear functions coded in X5CLR and acknowledge them.
        /// </summary>
        /// <remarks>
        /// WHO ASKS FOR THIS. Two SINTRAN paths write X5CLR then send CLRKICK:
        ///  - <c>ST0PSYS</c> (MP-P2-N500.NPL:3759) writes the constant 0o77 ("Clear data
        ///    tsb+cache+dump+forget process") and then POLLS X5CLR for zero up to 1000 times,
        ///    calling <c>ERRFATAL</c> if it never clears. Before this handler existed X5CLR
        ///    kept 0o77 forever (measured live: 0x003F after stop-system) so every shutdown
        ///    took the ERRFATAL branch.
        ///  - <c>LMPCLR</c> (MP-P2-N500.NPL:1222), commented "Clear-function; ND5000 only",
        ///    writes <c>SWPCLRMASK</c> taken from the swapper's message at SWMSG+5DP2 - i.e.
        ///    RUNTIME data, NOT 0o77. It does not poll. Hence: we READ the mask, never assume
        ///    a value (no-hardcoding rule).
        ///
        /// THE THREE WRITES are not guessed - they are what the REAL B30 microcode does,
        /// observed by executing OCB_KICK03 with X5CLR = 0o77 (test MailboxClrKickTests in
        /// Nuget\RetroCore.CPU.Microcode.ND5000UC\tests\):
        ///   CS 025627: [ext+0x12] w2 := 0001   X5CCL := 1   (cache-clear counter)
        ///   CS 025536: [ext+0x10] w2 := 0000   X5CLR := 0   (the acknowledge)
        ///   CS 025421: [ext+0x0C] w2 := FFFF   X5PRO := -1  (IDLE = "forget process")
        /// NOTE the carve summary's wording ("write X5CLR back with bit 15 cleared") is a
        /// compression and taken literally cannot work: 0o77 already has bit 15 clear, while
        /// SINTRAN polls for ZERO. The executed microcode settles it - a plain zero.
        ///
        /// NOT MODELLED, deliberately: the mask's cache / data-TSB / dump bits have no
        /// physical effect here because we model no ND-5000 cache or TSB - there is nothing
        /// to invalidate, so acknowledging is the complete correct behaviour. Also NOT
        /// implemented: <c>OCB_WAITSEX</c> (CS 0o25543), the spin on GLOBAL header word 0o24
        /// (byte 0x28). The carve says bit 15 of the mask arms it, but executing the routine
        /// with bit 15 SET produced the identical write set and never entered the spin, so its
        /// trigger is still [OPEN] - gap G9. ST0PSYS's 0o77 never sets bit 15.
        /// </remarks>
        private void ExecuteClearFunctions()
        {
            if (_extBlockBase == 0)
            {
                Log("KICK 3 (CLRKICK) ignored - mailbox extension block not configured yet");
                return;
            }

            // One lock for the whole read-modify-write: the ND-100 is polling X5CLR from
            // another thread and must never observe a half-applied acknowledge.
            lock (_mpm.SyncRoot)
            {
                ushort mask = ReadNd100Word(_extBlockBase + X5ClrByteOffset);

                // X5CCL, the counter SINTRAN reads/compares elsewhere.
                WriteNd100Word(_extBlockBase + X5CclByteOffset, 1);

                // X5PRO := -1 = "ND-500 IDLE" - the "forget process" half of the mask.
                WriteNd100Word(_extBlockBase + X5ProByteOffset, 0xFFFF);
                _lastX5Pro = -1;

                // LAST, and this ordering matters: X5CLR := 0 is the ND-100's release
                // signal. Writing it before the other two would let SINTRAN proceed while
                // X5CCL/X5PRO still held stale values.
                WriteNd100Word(_extBlockBase + X5ClrByteOffset, 0);

                Log($"KICK 3 (CLRKICK) mask=0x{mask:X4} -> X5CLR:=0 X5CCL:=1 X5PRO:=-1 " +
                    $"(ext block 0x{_extBlockBase:X8})");
            }
        }

        /// <summary>
        /// IDLEKICK (kick 6) -> the microcode's <c>OCB_KICK06</c> (CS 0o25561): forced
        /// de-schedule. Marks this CPU idle so SINTRAN's terminate can complete.
        /// </summary>
        /// <remarks>
        /// WHO ASKS FOR THIS. <c>TER51</c> (MP-P2-N500.NPL:2950) is the ND-500 TERMINATE path:
        ///     TER51:  FOR LOOPCOUNTER DO
        ///                 IDLEKICK; CALL XKICK500
        ///                 CALL GETC5PROC
        ///                 IF A=-1 GO OKRET          % X5PRO idle -> terminated cleanly
        ///             OD
        ///     TER52:  ESPTIMOUT                     % never went idle -> timeout error
        /// It sends kick 6 in a loop and leaves ONLY when X5PRO reads -1. With this kick
        /// unimplemented, every ND-500 terminate fell into ESPTIMOUT.
        ///
        /// X5PRO := -1 ("ND-500 IDLE") is the observable TER51 polls, and it is what the real
        /// microcode leaves behind - asserted against the executed control store in
        /// MailboxClrKickTests.OcbKick06_IdleKick_SetsX5ProIdle_WhichTer51PollsFor.
        ///
        /// DELIBERATELY PARTIAL - this is the minimum TER51 needs, not full OCB_KICK06 fidelity.
        /// The real routine also does CNTXTSAVE (when a process is loaded), OCB_CLNUP,
        /// UNLOCK_QUE and PRNOWR(SC14). OCB_CLNUP is gap G3 and matters: it REQUEUES the
        /// in-progress message (writes N5STA := 1, back to MSGN500) rather than discarding it, so
        /// a naive implementation that drops the current message would lose work in a way that
        /// only surfaces much later. Not modelled here rather than modelled wrongly.
        /// </remarks>
        private void GoIdle()
        {
            if (_extBlockBase == 0)
            {
                Log("KICK 6 (IDLEKICK) ignored - mailbox extension block not configured yet");
                return;
            }

            lock (_mpm.SyncRoot)
            {
                WriteNd100Word(_extBlockBase + X5ProByteOffset, 0xFFFF);
                _lastX5Pro = -1;
                Log($"KICK 6 (IDLEKICK) -> X5PRO:=-1 (ext block 0x{_extBlockBase:X8}); "
                    + "OCB_CLNUP requeue NOT modelled (gap G3)");
            }
        }

        /// <summary>
        /// Walk the ex-queue chain from X5BEX (extension block words 0-1, -1 = empty
        /// [NPL-V init; matches the chain sentinel]) - the microcode's ACTIVATE1 ->
        /// MSG_NEXTL path. Kick 1 (N100KICK) enters here DIRECTLY without touching
        /// X5ACT, like OCB_MES_K -> ACTIVATE [V].
        /// </summary>
        private bool WalkQueue()
        {
            uint bexHi = ReadNd100Word(_extBlockBase);
            uint bexLo = ReadNd100Word(_extBlockBase + 2);
            uint bex = (bexHi << 16) | bexLo;

            // DIAGNOSTIC [X5BEX address-space seam]: decode under competing conventions and peek
            // N5STA (word 2 = byte +4) at each - a real message header has N5STA = MSGN500(1).
            uint aAbs = (bex & 0xFFFFFF) << 1;                          // absolute word<<1 (current code)
            uint aRelW = _mpm.Start + ((bex & 0xFFFFFF) << 1);          // window-rel WORD (<<1)
            uint aByte = _mpm.Start + (bex & 0xFFFFFF);                  // window-rel/ND-500 D-space BYTE (no shift)
            // Dump the first 8 words at the BYTE interpretation so we can spot the message header
            // (a real msg has N5STA=MSGN500(1) somewhere, MICFU=3RMICV(1)); plus N5STA@+4 at the others.
            DbgLastWalk = $"bex=0x{bex:X8}(hi={bexHi:X4} lo={bexLo:X4})  " +
                $"BYTE=0x{aByte:X8} hdr=[{ReadNd100Word(aByte):X4} {ReadNd100Word(aByte + 2):X4} {ReadNd100Word(aByte + 4):X4} " +
                $"{ReadNd100Word(aByte + 6):X4} {ReadNd100Word(aByte + 8):X4} {ReadNd100Word(aByte + 10):X4} " +
                $"{ReadNd100Word(aByte + 12):X4} {ReadNd100Word(aByte + 14):X4}]  " +
                $"relW=0x{aRelW:X8}[+4={ReadNd100Word(aRelW + 4):X4}]  abs=0x{aAbs:X8}[+4={ReadNd100Word(aAbs + 4):X4}]";

            // PER-DOORBELL capture: FOLLOW THE WHOLE CHAIN read-only (same LINK-at-offset-0 convention
            // ProcessChainLocked uses: link = word0<<16 | word1, resolve = mpmStart + (link & 0xFFFFFF)),
            // logging each node's N5STA (word2/byte+4) and MICFU (word6/byte+12) AT THIS activation
            // instant. This shows whether the walk reaches the real message (e.g. 0x42C130 that the head
            // node's link points at) and what N5STA/MICFU it holds when the doorbell fires - the head
            // node 0x42BE30 is only a queue/list node (N5STA always 0). Cap the list. [diag 2026-07-21]
            if (_dbgWalks.Count < 256)
            {
                var wsb = new System.Text.StringBuilder(
                    $"#{_dbgWalks.Count} activation#{DbgServiceActive} X5BEX=0x{bex:X8}");
                uint node = aByte; // = mpmStart + (bex & 0xFFFFFF), the head node the servicer starts at
                for (int k = 0; k < 8; k++)
                {
                    ushort w0 = ReadNd100Word(node);
                    ushort w1 = ReadNd100Word(node + 2);
                    ushort n5sta = ReadNd100Word(node + 4);   // N5STA = word 2
                    ushort micfu = ReadNd100Word(node + 12);  // MICFU = word 6
                    wsb.Append($" | @0x{node:X8} N5STA=0x{n5sta:X4} MICFU=0x{micfu:X4} link=0x{w0:X4}{w1:X4}");
                    uint link = ((uint)w0 << 16) | w1;
                    if (link == 0xFFFFFFFF || link == 0) break;
                    node = _mpm.Start + (link & 0xFFFFFF);
                    if (node < _mpm.Start || node + 16 >= _mpm.Start + _mpm.Size) { wsb.Append(" [out-of-window]"); break; }
                }
                _dbgWalks.Add(wsb.ToString());
            }

            if (bex == 0xFFFFFFFF || bex == 0)
                return false; // empty chain (-1 [V]; 0 = uninitialized, emulator guard)

            // X5BEX holds the first message's ND-100 WORD address [D - same
            // convention as MAR and the LINK words]. The chain head is left
            // unmodified after the walk: answered messages are skipped on a
            // re-walk (N5STA != 1) and SINTRAN relinks the head on new inserts
            // (ITO500XQ). Whether the real microcode clears X5BEX is [?].
            // Octobus X5BEX = window-relative ND-500 D-space byte offset -> phys via ResolveMailboxLink
            // (mpmStart + offset), NOT the ND500 word<<1 (which lands outside the window). [V 2026-07-21]
            return _servicer.ProcessChain(((IServicerHost)this).ResolveMailboxLink(bex));
        }

        #endregion

        #region IServicerHost (the octobus station as the servicer's Samson host)

        /// <summary>
        /// Read one 16-bit ND-100 word (big-endian, full physical byte address) from
        /// the shared MPM RAM - the same byte pair the ND-100 window exposes.
        /// </summary>
        public ushort ReadNd100Word(uint byteAddress)
        {
            // Window bounds guard (octobus O1 review flag O1-2): the station has
            // no DMA fallback like the 3022 - an out-of-window address (e.g. a
            // 13B/14B destination outside the MPM) must not silently wrap through
            // the RAM address mask. The guard + big-endian access live in MpmWindow.
            return _mpm.ReadWord(byteAddress);
        }

        /// <summary>Write one 16-bit ND-100 word (big-endian) into the shared MPM RAM.</summary>
        public void WriteNd100Word(uint byteAddress, ushort value)
        {
            if (!_mpm.TryWriteWord(byteAddress, value))
            {
#if DEBUG_DETAIL
                if (_mpm.IsConfigured)
                    Log($"MAILBOX write OUTSIDE the MPM window dropped: 0x{byteAddress:X8} (window 0x{_mpm.Start:X8}+0x{_mpm.Size:X})");
#endif
            }
        }

        // ND-500 address 0 = the MPM window start (13B/14B RESIRD/RESIWR mapping,
        // same convention as the 3022 host).
        uint IServicerHost.Nd500AddressBase => _mpm.Start;

        // Octobus: X5BEX / LINK are WINDOW-RELATIVE ND-500 D-space BYTE offsets (same space as
        // START_MESS). phys = mpmStart + offset. [V 2026-07-21: X5BEX=0xBE30 -> node @0x42BE30]
        uint IServicerHost.ResolveMailboxLink(uint linkValue) => _mpm.Start + (linkValue & 0xFFFFFF);

        // Inverse: emulator byte address -> the window-relative byte offset stored in the mailbox
        // (X5FIF answer-ring slot), matching the X5BEX convention SINTRAN uses. [V 2026-07-21]
        uint IServicerHost.ToMailboxLink(uint messageByteAddress) => (messageByteAddress - _mpm.Start) & 0xFFFFFF;

        uint IServicerHost.MailboxHeaderBase => _mailboxHeaderBase;

        uint IServicerHost.CpuExtensionBlockBase => _extBlockBase;

        // On-demand fallback for the servicer's 3START path: the register-block base lives in the
        // patched control-store cell OFFSET (0o20), the same cell GET_CNTXT (0o13372) and
        // CNTXTLOAD (0o14746) jump to. LoadMmsPointersFromControlStore caches it at STAMIC0, but
        // if the cell is read too early (or that path did not run) the servicer asks here and
        // gets the live value instead of its 0x800 placeholder. Returns false while no store is
        // attached or the cell is still the unpatched zero.
        bool IServicerHost.TryGetContextBlockAreaBase(out uint byteBase)
        {
            byteBase = HaveControlStore ? ReadControlStoreLarg(0x10) : 0u;   // 0o20 OFFSET
            if (byteBase != 0 && LoadedContextBlockBase == 0)
            {
                LoadedContextBlockBase = byteBase;
            }
            return byteBase != 0;
        }

        // X5SEM test-and-set under the MPM window's SyncRoot (the atomicity domain
        // - see the F-oct-2 TSET audit item). Delegated to the shared MpmWindow so
        // the ND-100 CPU core and any other station lock the SAME domain.
        bool IServicerHost.TryTakeSemaphore(uint byteAddress) => _mpm.TryTakeSemaphore(byteAddress);

        /// <summary>
        /// This CPU's number as SINTRAN patched it into the control store (SAMSON_CPU): the
        /// index of its mailbox extension block. 0 until both addresses are known.
        /// </summary>
        int IServicerHost.MailboxCpuNumber
            => (_extBlockBase != 0 && _mailboxHeaderBase != 0 && _extBlockBase > _mailboxHeaderBase)
                ? (int)((_extBlockBase - _mailboxHeaderBase) / 256)
                : 0;

        void IServicerHost.ReleaseSemaphore(uint byteAddress) => _mpm.ReleaseSemaphore(byteAddress);

        /// <summary>
        /// The servicer wrote the answer (N5STA + ring insert already done under
        /// X5SEM inside the servicer): send the GIVEINT interrupt word to the
        /// ND-100 - ((LSYSPAR word 1 &amp; 037400) &gt;&gt; 3) | 100001 [V GIVEINT1
        /// 025440-41, carve-confirmed arithmetic: 5OMDNO=10B gives the observed
        /// 100401B]. The frame lands in the ND-100 card's receive FIFO and raises
        /// the level-13 input ident (40B) - the XN500 drain doorbell.
        /// </summary>
        /// <summary>
        /// Calls into <see cref="IServicerHost.AnswerWritten"/> - one per monitor-call answer.
        /// </summary>
        /// <remarks>
        /// A1/A2 measured 2026-09-04 (run330): every forwarded monitor call costs SINTRAN a FIXED
        /// 16.243M ND-100 instructions (52 of 65 calls identical to five significant figures), and
        /// the ND-100 octobus card counted ZERO inbound interrupts across the whole `run` step -
        /// against 1599 during `place-domain`, which completes normally. A fixed cost is a timeout
        /// expiring, not work, so the suspicion is that the completion signal never arrives.
        /// These four counters separate the three ways that can happen, which are indistinguishable
        /// from outside: never called, called and suppressed by the guard below, or called and sent
        /// but not delivered.
        /// </remarks>
        public long AnswerWrittenCalls;

        /// <summary>Answers suppressed by the guard because the mailbox base was never learned.</summary>
        public long AnswerWrittenNoMailbox;

        /// <summary>Answers suppressed by the guard because no fabric is attached.</summary>
        public long AnswerWrittenNoFabric;

        /// <summary>Answers that actually handed a GIVEINT frame to the fabric.</summary>
        public long AnswerWrittenFramesSent;

        /// <summary>
        /// The last GIVEINT frame word composed, so a meaningless one is visible rather than silent.
        /// </summary>
        /// <remarks>
        /// The word is built from <c>LSysparWord1</c>. If SINTRAN never sent CMSYSPAR - or we never
        /// latched it - the composed word degenerates to <c>0x8001</c>, and per the octobus rules an
        /// unrecognised frame is SILENTLY SWALLOWED at the far end: the receiver reads it out and
        /// dispatches nowhere, and neither end reports anything. That failure is invisible unless
        /// the word itself is printed, which is why this is kept.
        /// </remarks>
        public ushort AnswerWrittenLastFrame;

        void IServicerHost.AnswerWritten(uint messageByteAddress)
        {
            AnswerWrittenCalls++;

            // COUNT THE TWO SUPPRESSION REASONS SEPARATELY. Returning silently here means the
            // ND-100 is never told its answer is ready, and it then discovers the answer only by
            // timing out - which is exactly the fixed per-call cost A1 measured. A bare `return`
            // makes that indistinguishable from "the answer path was never reached at all".
            if (_mailboxHeaderBase == 0)
            {
                AnswerWrittenNoMailbox++;
                return;
            }
            if (Fabric == null)
            {
                AnswerWrittenNoFabric++;
                return;
            }

            // THE MICROCODE'S OWN ARITHMETIC - do not "correct" it.
            // GIVEINT1 @025440-025441, RAW words (MICRO-5800-B30.DATA, 2026-09-09):
            //     025440  20 00 00 09 dd 31 50 00 | 00 00 00 00 2b 21 3f 00   SC12 := SARG(0x3F00) AND SC10
            //     025441  70 00 00 09 dd 51 50 00 | 00 00 00 00 1d 02 80 01   SC12 := SARG(0x8001) OR SC12 -> ACCP_WRITE
            // There is NO shift: the listing's "IX/8" on 025440 is the SCAL/MARG bit overlap on a
            // word that has no address arithmetic (ND5000-MICROCODE-COMPLETE-REFERENCE 2026-08-24
            // §"the overlap that causes the wrong readings"), and the ladder's microword CPU running
            // these two words produced exactly (SYSPAR & 0x3F00) | 0x8001 (run672/run675 traces).
            // The ">> 3" this line carried from 2026-08 to 2026-09-09 compensated for LSYSPAR word 1
            // being parsed one byte late (0x0800 instead of 0x0108, see the CMSYSPAR handler): with
            // the ident byte in place the plain expression yields 100401B = 0x8101 = station 1, the
            // value observed on the live machine.
            ushort interruptWord = (ushort)((LSysparWord1 & 0x3F00) | 0x8001);

            // ── EXPERIMENT ONLY, OFF BY DEFAULT ──────────────────────────────────────────────
            // RETROCORE_ND5000_GIVEINT_STATION=<n> forces the destination station field (bits 13-8)
            // of the GIVEINT word.
            //
            // THIS IS NOT A FIX AND MUST NOT BECOME ONE. Measured 2026-09-04 (run332): our
            // LSysparWord1 carries 5OMDNO=3, so this expression yields 0x8061, whose destination
            // field is 0 - and OctobusFabric.SendFrame drops destination 0 as an illegal station,
            // silently. 737 answers sent, 0 delivered, and SINTRAN then discovers each answer only
            // by timing out: a fixed 16.243M ND-100 instructions, ~13.6 s, on EVERY monitor call.
            //
            // The open question is why SINTRAN allocated 5OMDNO=3 when the microcode's divide-by-8
            // needs 8 or more for station 1 (CONOMD's body is not in the carved NPL tree). Until
            // that is answered, forcing the station here only tells us whether the station-0
            // diagnosis is RIGHT - it does not address the cause, and shipping it would bury a
            // wrong OMD under a hardcoded destination.
            //
            // Read the result as a discriminator, nothing more:
            //   cost collapses  -> the diagnosis holds, go fix the OMD;
            //   cost unchanged  -> the station-0 theory is wrong and days are saved.
            string forceStation = System.Environment.GetEnvironmentVariable("RETROCORE_ND5000_GIVEINT_STATION");
            if (!string.IsNullOrEmpty(forceStation)
                && byte.TryParse(forceStation, out byte stn) && stn <= 0x3F)
            {
                interruptWord = (ushort)((interruptWord & ~0x3F00) | (stn << 8));
            }

            // ── EXPERIMENT ONLY, OFF BY DEFAULT ──────────────────────────────────────────────
            // RETROCORE_ND5000_FORCE_OMD=<n> recomputes the whole GIVEINT word from OMD n,
            // through the microcode's own arithmetic, instead of the captured LSysparWord1.
            //
            // WHY THIS EXPERIMENT EXISTS (2026-09-06, PLAN.md A0). Decoding the word against the
            // octobus frame layout (C=15, station=13-8, E=7, K=6, M=5, S=4, code=3-0):
            //   OMD 8 -> 0x8101 = C + station 1 + E/K/M/S all clear + code 1
            //            = a clean IDENT-1 frame - the class CON5IDENT binds to the ND-500
            //              driver's datafield and level. The fast consume path.
            //   OMD 3 -> 0x8061 = station 0 (dropped); station-forced 0x8161 sets K AND M -
            //            a malformed kick, which SINTRAN rightly ignores (run333: 663 delivered,
            //            zero consumed).
            // So the contract is 5OMDNO = 8*station, SINTRAN's CONOMD allocated 3 on our config
            // (first-free from a global 16-entry table; what claims 0-7 on real iron is not in
            // the carved corpus), and every answer waits out one watchdog period (8.1215M
            // instrs) instead. Forcing OMD 8 here is the run333-style DISCRIMINATOR for that
            // chain: cost collapses -> chain proven, go make the allocation land at 8
            // legitimately; cost unchanged -> the ident-decode reading is wrong too, stop.
            // THIS IS NOT A FIX AND MUST NOT BECOME ONE - it papers over SINTRAN's real 5OMDNO.
            string forceOmd = System.Environment.GetEnvironmentVariable("RETROCORE_ND5000_FORCE_OMD");
            if (!string.IsNullOrEmpty(forceOmd)
                && byte.TryParse(forceOmd, out byte omdOverride) && omdOverride <= 0x3F)
            {
                // 2026-09-09: the microcode's arithmetic has no shift (see above); this experiment
                // now forces the STATION byte of word 1 through the same plain expression. Its
                // "5OMDNO = 8*station" reading above was the same mistake as the old ">> 3".
                interruptWord = (ushort)((((ushort)(omdOverride << 8)) & 0x3F00) | 0x8001);
            }

            AnswerWrittenLastFrame = interruptWord;
            AnswerWrittenFramesSent++;
#if DEBUG_DETAIL
            Log($"MAILBOX answer @word 0x{messageByteAddress >> 1:X6}: GIVEINT frame {Numeric.Num2Str(interruptWord)} -> ND-100");
#endif
            Fabric.SendFrame(StationNumber, interruptWord);
        }

        void IServicerHost.ServicerLog(string message) => Log(message);

        #endregion

        #region Octobus side (frames arriving from the bus)

        /// <summary>
        /// Handle an incoming octobus frame. The fabric has already rewritten
        /// bits 13-8 to the SOURCE station (receive format).
        ///
        /// Routing per ND-05.020.01 chapter 5.3.1:
        /// - Emergency (C=1, E=1): decoded here ("hardware or octobus driver")
        /// - Kick (C=1, K=1): direct to microprogram via AOB + ATRAP + OMESS
        /// - Multibyte SOMB/EOMB (C=1, M=1): OMD 0/3 -> ACCP itself, else microprogram
        /// - Ident (C=1, E=K=M=0): direct to microprogram via AOB + ATRAP + OMESS
        /// - Data (C=0): body byte of the multibyte message in progress
        /// </summary>
        public override ushort[]? HandleFrame(ushort frame, byte sourceStation)
        {
            // DIAGNOSTIC: surface every inbound frame before decoding so a harness can
            // trace exactly what the ND-100 (SINTRAN) sends to this ND-5000 station.
            FrameObserved?.Invoke(frame, sourceStation);

            bool isControl = (frame & (ushort)OctobusFrameBits.C_Control) != 0;
            bool isBroadcast = (frame & (ushort)OctobusFrameBits.B_Broadcast) != 0;
            bool isEmergency = (frame & (ushort)OctobusFrameBits.E_Emergency) != 0;
            bool isKick = (frame & (ushort)OctobusFrameBits.K_Kick) != 0;
            bool isMultibyte = (frame & (ushort)OctobusFrameBits.M_Multibyte) != 0;

            if (isControl && isEmergency)
            {
#if DEBUG_DETAIL
                Log($"Frame {Numeric.Num2Str(frame)} from {Numeric.Num2Str(sourceStation)}: EMERGENCY code {Numeric.Num2Str((ushort)(frame & 0xFF))}");
#endif
                HandleEmergency((byte)(frame & 0xFF));
                return null;
            }

            // A terminated (244B) ACCP still runs its 68000 comm loop at the top of the
            // communication loop (carve §5.3.9/§5.3.11): only the MICROPROGRAM is stopped.
            // It must still answer ACCP command-library messages - notably the ALIVE CHECK
            // (CMALI 037B) SINTRAN sends right after a terminate to confirm it succeeded
            // (no reply => "Impossible to terminate ACCP after timeout"). So while idle,
            // let OMD-0/3 ACCP multibyte commands (SOMB/EOMB + their open-message data
            // body) through to be answered; keep ignoring kicks / microprogram traffic.
            if (_accpIdle)
            {
                int idleOmd = frame & (ushort)OctobusFrameBits.CodeMask;
                bool accpMultibyte = isControl && isMultibyte
                    && (idleOmd == 0 || idleOmd == 3);
                bool accpBodyByte = !isControl && _accpMessage.IsOpen; // data of an open ACCP message
                if (!accpMultibyte && !accpBodyByte)
                {
#if DEBUG_DETAIL
                    Log($"Frame {Numeric.Num2Str(frame)} from {Numeric.Num2Str(sourceStation)}: IGNORED - ACCP is idle (terminated)");
#endif
                    return null;
                }
                // else fall through: answer the ACCP command (e.g. CMALI) even while idle
            }

            if (isControl && isKick && !isMultibyte)
            {
                // Kick message. Broadcast is NOT allowed for kicks (page 336).
                if (isBroadcast)
                {
#if DEBUG_DETAIL
                    Log($"Frame {Numeric.Num2Str(frame)} from {Numeric.Num2Str(sourceStation)}: broadcast KICK rejected (not allowed, page 336)");
#endif
                    return null;
                }

                int kickNumber = frame & 0x3F;

                // Count EVERY decoded kick, enabled or not - see KickCounts.
                KickCounts[kickNumber]++;

                // Kicks are written directly to the microprogram via AOB with
                // ATRAP + OMESS (chapter 5.3.1) - but only when kicks are enabled.
                if (_kicksEnabled)
                {
#if DEBUG_DETAIL
                    Log($"KICK {kickNumber} from {Numeric.Num2Str(sourceStation)} -> AOB (ATRAP+OMESS)");
#endif
                    // A PARKED microword CPU (the C# MON seam holds it with Stopped=1) does not
                    // consume AOB, so every kick that arrives meanwhile would queue up and be
                    // delivered as one burst at the unpark. Measured 2026-09-08 (ND5000UC
                    // run666): 77 kick-1 words, every kick SINTRAN had sent during the run,
                    // hit the microcode in the microwords after `run`'s 3START; each one nested
                    // OCB_MES_K -> ACTIVATE -> LOCK_QUE -> LOCK_COM2 four pushes deep while
                    // SINTRAN still held X5SEM, and the 4-deep microcode stack was destroyed.
                    // Real hardware never parks, so it never sees such a burst. While parked,
                    // the kick's meaning is served by the C# path (KickReceived -> DrainDoorbells,
                    // the 3START stand-in re-rings X5ACT so the IDLE poll activates after the
                    // unpark); only the AOB word is withheld.
                    bool microwordParked = _microcodeAdapter != null && _microcodeAdapter.Cpu.State.Stopped != 0;
                    if (microwordParked)
                    {
                        KicksNotQueuedWhileParked++;
                    }
                    else
                    {
                        LoadAob(frame, atrap: true, omess: true);
                    }
                    KickReceived?.Invoke(kickNumber);

                    // O1: kick 1 (N100KICK) is the PREEMPT doorbell - it enters the
                    // queue walk DIRECTLY, like OCB_MES_K -> ACTIVATE [V microcode
                    // 016424-425: exact word 100501B short-circuits to ACTIVATE],
                    // without touching the X5ACT flag. The idle-wakeup path is the
                    // X5ACT poll (ServiceMailbox), NOT the kick [NPL-V ACT51/ACT52].
                    //
                    // R1b (was the O1 conversion site): with a threaded consumer
                    // registered (MailboxDoorbell subscribed = the CPU thread's
                    // waker), the kick only sets the pending flag and signals -
                    // the walk itself runs on the CPU thread via DrainDoorbells()
                    // (single-threaded-servicer contract, architecture §3.2).
                    // Without a subscriber (inline/deterministic test mode) the
                    // walk stays synchronous, exactly the O1 behavior.
                    //
                    // THE KICK TABLE. The microcode's OCB_DECODE -> OCB_MES_K computes
                    // VECT := word & 0o77 and JMPRELs into OCB_DEC_K (016430), a 64-entry
                    // table: 0 -> NOTREC; 1,2 -> ACTIVATE; 3 -> OCB_KICK03; 4,5 ->
                    // OCB_KICK05; 6 -> OCB_KICK06; 7-63 -> OCB_KICK64 (UNLOCK_QUE +
                    // NOTREC 204). See the gap register:
                    // NDInsight\SINTRAN\ND5000\OCTOBUS-KICK-AND-MAILBOX-GAP-REGISTER-2026-07-30.md
                    switch (kickNumber)
                    {
                        case 1:
                        case 2:
                            // ACTIVATE. The microcode sends BOTH 1 and 2 here; only
                            // N100KICK=1 has a known NPL sender (ACT52, MP-P2-N500.NPL:3032),
                            // but the table is explicit so 2 must not fall through silently.
                            if (_mailboxHeaderBase != 0)
                            {
                                // A kick to a CPU that is executing takes its process off the
                                // CPU first (ACTIVATE 024723: CNTXTSAVE, OCB_CLNUP, then the
                                // walk), whoever sent it: the ND-100 (station 1), or another
                                // ND-5000 with WEXT, which is how SINTRAN's swapper reaches a
                                // second CPU. The host only notes the request here; the CPU's
                                // own thread acts on it between two instructions, so the sender
                                // never waits for this CPU. A CPU's kick to itself takes
                                // nothing off. Same rule as nd100x, where the WEXT case was
                                // measured 12-OCT-2026 (station 072B: 46 preempts, 46 resumes).
                                if (sourceStation != StationNumber)
                                {
                                    _servicer.ProcessHost?.OnPreemptKick();
                                }
                                if (MailboxDoorbell != null)
                                {
                                    System.Threading.Interlocked.Exchange(ref _kickDoorbellPending, 1);
                                    MailboxDoorbell.Invoke();
                                }
                                else
                                {
                                    WalkQueue();
                                }
                            }
                            break;

                        case 3:
                            // CLRKICK -> OCB_KICK03 (CS 0o25522), the cache-clear protocol.
                            ExecuteClearFunctions();
                            break;

                        case 6:
                            // IDLEKICK -> OCB_KICK06 (CS 0o25561), forced de-schedule.
                            GoIdle();
                            break;

                        default:
                            // 0 and 7-63 land on NOTREC in the real microcode, which REPORTS
                            // the unrecognised kick and releases the queue lock. Kicks 4/5
                            // (OCB_KICK05) and 6 (OCB_KICK06) are not implemented yet - gaps
                            // G5 and G2 - and OCB_KICK06 matters: SINTRAN's TER51
                            // (MP-P2-N500.NPL:2950) sends IDLEKICK=6 in a loop and only
                            // leaves when X5PRO reads -1, else it falls into TER52 ESPTIMOUT.
                            // Log UNCONDITIONALLY: swallowing these silently is exactly why
                            // the kick-3 gap survived unnoticed until stop-system was fixed.
                            Log($"KICK {kickNumber} from {Numeric.Num2Str(sourceStation)} " +
                                "NOT IMPLEMENTED (microcode would run " +
                                (kickNumber == 6 ? "OCB_KICK06 - SINTRAN TER51 will ESPTIMOUT"
                                 : kickNumber == 4 || kickNumber == 5 ? "OCB_KICK05"
                                 : "NOTREC 204") + ")");
                            break;
                    }
                }
                else
                {
                    KicksDroppedDisabled++;
                }
#if DEBUG_DETAIL
                if (!_kicksEnabled)
                {
                    Log($"KICK {kickNumber} from {Numeric.Num2Str(sourceStation)} DROPPED - kicks not enabled");
                }
#endif
                return null;
            }

            if (isControl && isMultibyte)
            {
                // SOMB (S=1) or EOMB (S=0). OMD number is the 4-bit code field in
                // bits 3-0 - ND-05.017.01 §3.3.1 states CMD numbers run 0..15, which
                // is what pins this at a nibble rather than the 5-bit NumberMask.
                bool isStart = (frame & (ushort)OctobusFrameBits.S_StartStop) != 0;
                int omd = frame & (ushort)OctobusFrameBits.CodeMask;

                if (omd == 0 || omd == 3)
                {
                    // Consumed by the ACCP itself (octobus test programs / ACCP library)
                    if (isStart)
                    {
#if DEBUG_DETAIL
                        Log($"SOMB from {Numeric.Num2Str(sourceStation)}, OMD {omd} - ACCP collecting multibyte message");
#endif
                        _accpMessage.Begin(sourceStation);
                    }
                    else if (_accpMessage.IsOpen)
                    {
                        // EOMB: message complete
                        byte[] message = _accpMessage.Complete();
                        _lastAccpMessage = message;

#if DEBUG_DETAIL
                        Log($"EOMB, OMD {omd}: ACCP message complete, {message.Length} byte(s), cmd={Numeric.Num2Str(message.Length >= 3 ? message[2] : (ushort)0)}");
#endif
                        // OMD 3 = the ACCP command library: interpret the message.
                        // OMD 0 = the Octobus Test Protocol, answered by the ACCP
                        // firmware itself (ND-05.020.01 ~3930: "OMD 0 is reserved
                        // for octobus test programs"; the microprogram has no
                        // multibyte driver, manual ~4071 + B30 control store).
                        if (omd == 3)
                        {
                            // G10 instrumentation: record the command and whether it answered.
                            // A command that produces no reply is what makes SINTRAN time out and
                            // send 244B TERMINATE ACCP, which stops the microprogram for the rest
                            // of the run.
                            int repliesBefore = _accpReplyCount;
                            ExecuteAccpMultibyteCommand(message);
                            bool answered = _accpReplyCount > repliesBefore;
                            if (!answered)
                                AccpUnansweredCount++;
                            if (AccpCommandLog.Count < 256)
                            {
                                byte cmd = message.Length >= 3 ? message[2] : (byte)0;
                                AccpCommandLog.Add(
                                    $"cmd={System.Convert.ToString(cmd, 8)}B len={message.Length} "
                                    + (answered ? "answered" : "NO-REPLY"));
                            }
                        }
                        else
                            AnswerTestProtocolMessage(message, _accpMessage.Source);
                    }
                    return null;
                }

                // OMD > 3 (and not 0): forwarded to the microprogram like all
                // other non-ACCP octobus traffic
#if DEBUG_DETAIL
                Log($"Multibyte {(isStart ? "SOMB" : "EOMB")} from {Numeric.Num2Str(sourceStation)}, OMD {omd} -> AOB (microprogram)");
#endif
                LoadAob(frame, atrap: true, omess: true);
                return null;
            }

            if (isControl)
            {
                // Ident message (C=1, E=K=M=0). Broadcast not allowed (page 336).
                if (isBroadcast)
                {
#if DEBUG_DETAIL
                    Log($"Frame {Numeric.Num2Str(frame)} from {Numeric.Num2Str(sourceStation)}: broadcast IDENT rejected (not allowed, page 336)");
#endif
                    return null;
                }

                // Idents activate a process in the destination (IDENT ENTRIES);
                // on the ND-5000 they are delivered to the microprogram via AOB.
#if DEBUG_DETAIL
                Log($"IDENT {Numeric.Num2Str((ushort)(frame & 0x1F))} from {Numeric.Num2Str(sourceStation)} -> AOB (microprogram)");
#endif
                LoadAob(frame, atrap: true, omess: true);
                return null;
            }

            // C=0: data byte. Either the body of an ACCP-internal multibyte message,
            // or microprogram-bound data (part of a multibyte message to OMD > 3).
            if (_accpMessage.IsOpen)
            {
#if DEBUG_DETAIL
                Log($"Data byte {Numeric.Num2Str((ushort)(frame & 0xFF))} from {Numeric.Num2Str(sourceStation)} -> ACCP message body ({_accpMessage.Count + 1} bytes)");
#endif
                _accpMessage.AddByte((byte)(frame & 0xFF));
                return null;
            }

#if DEBUG_DETAIL
            Log($"Data byte {Numeric.Num2Str((ushort)(frame & 0xFF))} from {Numeric.Num2Str(sourceStation)} -> AOB (microprogram)");
#endif
            LoadAob(frame, atrap: true, omess: true);
            return null;
        }

        /// <summary>
        /// Handle an emergency message (C=1, E=1). Emergencies bypass all queues
        /// and are decoded even when the ACCP is idle.
        /// </summary>
        /// <summary>
        /// Master-clear / reset the attached ND-5000 CPU and leave it in the
        /// microcode IDLE state (parked on WAIT) - NOT executing macrocode from
        /// PC=0. On real hardware a master-clear restarts the microcode at
        /// INIT_ND5000, which runs its init and then idles waiting for a mailbox
        /// activation; it never runs macro code from address 0.
        ///
        /// CpuND500.Reset() clears stopMode to NONE (runnable) and zeroes the
        /// registers, so we MUST re-park on WAIT afterwards, exactly as
        /// AttachRealCpu does at attach time. Without this, a boot-time master
        /// clear from SINTRAN's CH5CPUPRESENT presence scan (which sends emergency
        /// 241B to every ND-5000 station) launches the CPU run thread into garbage
        /// at PC=0 - observed as a runaway CPU (100% host core, never re-parking)
        /// during a full SINTRAN boot over the octobus.
        ///
        /// Called from the ND-100/fabric thread (like the pre-existing Reset call
        /// it replaces); the run thread was parked on _wake and only re-checks
        /// stopMode after a doorbell, so WAIT is already in place before it can run.
        /// </summary>
        private void ResetCpuToIdle()
        {
            if (_cpu == null)
                return;
            _cpu.Reset();
            // Re-park on WAIT = the microcode IDLE state. Guard CpuRegisters: a real
            // CpuND500 always exposes it, but lightweight test doubles (which have no
            // run thread and therefore cannot run away) may not - they need no re-park.
            var regs = _cpu.CpuRegisters;
            // The stop mode is on the CPU class in this repository. Every real ND-500 CPU is a
            // CpuBase; a test double that is not one gets no park, as one without registers got none.
            if (regs != null && _cpu is RetroCore.CPU.Base.CpuBase cpuBase)
                cpuBase.EnterStopMode(RetroCore.CPU.Base.StopMode.WAIT, cpuBase.LastStopReason);
        }

        private void HandleEmergency(byte code)
        {
            switch (code)
            {
                case EmergencyMasterClear:
                    // 241B: master clear - resets the ACCP and the ND-5000 CPU
#if DEBUG_DETAIL
                    Log("EMERGENCY 241B MASTER CLEAR - resetting station state and ND-5000 CPU");
#endif
                    ResetStation();
                    ResetCpuToIdle(); // reset AND re-park on IDLE (see ResetCpuToIdle)
                    MasterCleared?.Invoke();
                    break;

                case EmergencyContinueAccp:
                    // 242B: continue ACCP - sent by CH5CPUPRESENT right after
                    // master clear ("continue accp" frame) to let the ACCP run
                    // its self-test / startup sequence
#if DEBUG_DETAIL
                    Log("EMERGENCY 242B CONTINUE ACCP - leaving idle loop");
#endif
                    ContinueAccp();
                    break;

                case EmergencyTerminateAccp:
                    // 244B: terminate - ACCP program enters its idle loop; the terminate
                    // is hardware-decoded (no reply). It STOPS the microprogram, so a
                    // following CMALI alive-check must report "not running" (Messnak-7).
                    // Used by the ND-500 monitor on ACCP timeout (chapter 5.3.9).
#if DEBUG_DETAIL
                    Log("EMERGENCY 244B TERMINATE ACCP - entering idle loop");
#endif
                    // G10: capture WHAT LED HERE. 244B is sent on ACCP timeout, so the command
                    // that went unanswered is in this tail. Snapshot before anything else can
                    // add to the record.
                    {
                        int from = AccpCommandLog.Count > 12 ? AccpCommandLog.Count - 12 : 0;
                        AccpLogAt244B =
                            $"244B TERMINATE after {AccpCommandLog.Count} ACCP commands, "
                            + $"{AccpUnansweredCount} unanswered. Last {AccpCommandLog.Count - from}: "
                            + string.Join(" | ", AccpCommandLog.GetRange(from, AccpCommandLog.Count - from));
                    }
                    _accpIdle = true;
                    _microprogramRunning = false;
                    // Terminate stops the microprogram - park the microword tick loop to match
                    // (invariant: _microprogramRunning == false => the tick loop is parked). No-op
                    // on the functional path.
                    _microcodeAdapter?.ParkOnIdle();
                    break;

                default:
                    // Other emergency opcodes (R/H interpretation bits, Appendix 2
                    // section 2.6) are not modelled yet
#if DEBUG_DETAIL
                    Log($"EMERGENCY {Numeric.Num2Str(code)} - not modelled, ignored");
#endif
                    break;
            }
        }

        #endregion

        #region Microprogram side (AOB read / AIB write)

        /// <summary>
        /// Adopt an attached microcode CPU's access-module registers as this station's
        /// AOB/AIB/flag state.
        /// </summary>
        /// <param name="access">
        /// The CPU's register file (<c>cpu.Regs.Access</c>).
        /// </param>
        /// <remarks>
        /// After this call the ACCP side (this station) WRITES the module and the
        /// microprogram READS it, which is the real direction of the hardware. The two
        /// events carry the other direction:
        ///  - <c>OnAobRead</c> - the microprogram consumed a word, so AOBF/ATRAP have
        ///    already been cleared by the module and the ACCP may refill from its queue.
        ///  - <c>OnAibWritten</c> - the microprogram handed a word to the ACCP.
        /// Anything already staged is pushed across immediately, so attaching after a
        /// word is queued does not lose it.
        /// <para>
        /// Public so the seam can be exercised with a bare
        /// <see cref="RetroCore.CPU.Microcode.ND5000UC.AccessModule"/> - it has no
        /// dependencies, so proving the wire does not require standing up a CpuND5000UC
        /// and a microcode image.
        /// </para>
        /// </remarks>
        public void AttachAccessModule(RetroCore.CPU.Microcode.ND5000UC.AccessModule access)
        {
            if (access == null)
            {
                throw new ArgumentNullException(nameof(access));
            }

            _access = access;
            PushAobToAccessModule();
            access.OnAobRead += OnMicrocodeReadAob;
            access.OnAibWritten += OnMicrocodeWroteAib;
        }

        /// <summary>
        /// Mirror the ACCP-side AOB state into the attached access module.
        /// </summary>
        /// <remarks>
        /// No-op when no microcode CPU is attached.
        /// <para>
        /// OMESS IS mirrored (2026-09-08): it is AFLAG bit 12, the access module's
        /// <c>OcbPending</c>. Until now this method said "OMESS has no access-module field
        /// ... stays station-local", so every octobus KICK reached the microcode with ATRAP
        /// (bit 5) only. SCAN_ACCP then took bit 5 -> TRAP_OCBA -> TRAP_ATRP: the kick word
        /// 0x8141 was treated as an asynchronous ACCP trap, answered NOTREC (0x87), and the
        /// next kick did the same - the CPU never reached the X5ACT poll or OCB_MES_K, so the
        /// user process SINTRAN started with `run` was never activated (ND5000UC run662 trace:
        /// AFLAG read 0x220 on every IDLE pass, the loop IDLE_1 -> SCAN_ACCP -> TRAP_OCBA ->
        /// ... -> UNLOCK_QUE forever). With bit 12 set SCAN_ACCP1 goes TRAP_OCBAK -> TRAP_OMESS
        /// -> OCB_MES_K, whose exact-match on 0o100501 short-circuits to ACTIVATE (the
        /// message-processing reference, "drive kicks through the dispatch").
        /// </para>
        /// </remarks>
        private void PushAobToAccessModule()
        {
            if (_access == null)
            {
                return;
            }

            _access.Aob = _aob;
            _access.AobFull = _aobf ? 1 : 0;
            _access.Atrap = _atrap ? 1 : 0;
            _access.OcbPending = _omess ? (byte)1 : (byte)0;
        }

        /// <summary>
        /// The microprogram read AOB through the access module (A,SPEC,AOB).
        /// </summary>
        /// <param name="value">
        /// The word the microprogram consumed. Unused here - the station only needs to
        /// know that the buffer freed.
        /// </param>
        /// <remarks>
        /// <see cref="RetroCore.CPU.Microcode.ND5000UC.AccessModule.ReadAob"/> has
        /// already cleared AOBF and ATRAP on its side, so this only syncs the station's
        /// mirror and lets the ACCP refill from its queue - the same top-up the boot-time
        /// two-word ASTS_BADAP reply depends on.
        /// </remarks>
        private void OnMicrocodeReadAob(uint value)
        {
            _aobf = false;
            _atrap = false;
            _omess = false;

            if (_aobQueue.Count > 0)
            {
                AobEntry next = _aobQueue.Dequeue();
                _aob = next.Value;
                _aobf = true;
                _atrap = next.Atrap;
                _omess = next.Omess;
                PushAobToAccessModule();
                AobLoaded?.Invoke();
                return;
            }

            // Nothing queued: the access module cleared AOBF and ATRAP itself in ReadAob, but
            // OMESS (OcbPending, AFLAG bit 12) is the station's to take down with the word it
            // belonged to - otherwise SCAN_ACCP1 would re-enter TRAP_OCBAK for a kick already
            // consumed.
            PushAobToAccessModule();
        }

        /// <summary>
        /// The microprogram wrote AIB through the access module (D,SPEC,AIB).
        /// </summary>
        /// <param name="value">
        /// The word handed to the ACCP.
        /// </param>
        /// <remarks>
        /// Routed into the ordinary <see cref="MicroWriteAib"/> path so direct octobus
        /// forwarding and ACCP command mode behave identically however the word arrived.
        /// AIBF is then cleared on the module whenever the ACCP consumed the word, which
        /// is the RAIBF the microcode's ACCP_WRITE spin is waiting for.
        /// </remarks>
        private void OnMicrocodeWroteAib(uint value)
        {
            MicroWriteAib((ushort)value);

            if (_access != null)
            {
                _access.AibFull = _aibf ? 1 : 0;
            }
        }

        /// <summary>
        /// Load a word into AOB. If AOB is still full the word is queued
        /// (models the ACCP firmware buffering messages in its RAM).
        /// </summary>
        private void LoadAob(ushort value, bool atrap, bool omess)
        {
            if (_aobf)
            {
                AobEntry entry;
                entry.Value = value;
                entry.Atrap = atrap;
                entry.Omess = omess;
                _aobQueue.Enqueue(entry);
#if DEBUG_DETAIL
                Log($"AOB busy - queued {Numeric.Num2Str(value)} (atrap={atrap}, omess={omess}), queue depth {_aobQueue.Count}");
#endif
                return;
            }

            _aob = value;
            _aobf = true;
            _atrap = atrap;
            _omess = omess;
            // Make it visible to the microprogram in the same step it becomes true here;
            // a staged word the microcode cannot see is the defect this wiring removes.
            // PROVEN NOT VACUOUS: commenting out this one call fails 4 of the 7 tests in
            // OctobusND5000AccessSeamTests.
            PushAobToAccessModule();
#if DEBUG_DETAIL
            Log($"AOB <= {Numeric.Num2Str(value)} (AOBF=1, ATRAP={(atrap ? 1 : 0)}, OMESS={(omess ? 1 : 0)})");
#endif
            AobLoaded?.Invoke();
        }

        /// <summary>
        /// Microprogram reads AOB (microcode: A,SPEC,AOB in ACCP_READ at CS 016371).
        /// AOBF and ATRAP are automatically reset by hardware on read
        /// (ND-05.020.01 page 108). The next queued word, if any, is then loaded.
        /// </summary>
        public ushort MicroReadAob()
        {
            ushort value = _aob;

            // Hardware auto-clears AOBF and ATRAP when the ND-5000 reads AOB
            _aobf = false;
            _atrap = false;
            _omess = false;

#if DEBUG_DETAIL
            Log($"Micro reads AOB => {Numeric.Num2Str(value)} (AOBF/ATRAP auto-cleared), {_aobQueue.Count} queued");
#endif

            // ACCP firmware refills AOB from its queue
            if (_aobQueue.Count > 0)
            {
                AobEntry next = _aobQueue.Dequeue();
                _aob = next.Value;
                _aobf = true;
                _atrap = next.Atrap;
                _omess = next.Omess;
                AobLoaded?.Invoke();
            }

            return value;
        }

        /// <summary>
        /// Microprogram sets/clears the ACCPTRAP bit in the modus register.
        /// With ACCPTRAP set, the next AIB word is an ACCP command instead of
        /// raw octobus data (chapter 5.3.7).
        /// </summary>
        public void MicroSetAccpTrap(bool value)
        {
            _accpTrap = value;
        }

        /// <summary>
        /// Microprogram writes a word to AIB (microcode: D,SPEC,AIB in ACCP_WRITE
        /// at CS 016402). Depending on state, the ACCP either forwards the word
        /// directly to the octobus or interprets it as a command:
        ///
        /// - Kicks enabled and ACCPTRAP clear: word goes STRAIGHT to the octobus,
        ///   no protocol handling by the ACCP (chapter 5.3.1). The word is a
        ///   16-bit software-format frame with the destination in bits 13-8.
        /// - Otherwise: word is an ACCP command (1-3), answered via AOB with
        ///   ATRAP NOT set ("ATRAP is not set when the microprogram asks for
        ///   data from the ACCP", chapter 5.3.1).
        /// </summary>
        public void MicroWriteAib(ushort value)
        {
            if (_accpIdle)
            {
                // Terminated ACCP consumes nothing; AIBF would stay set forever
                // (this is exactly the hang chapter 5.3.9 describes)
#if DEBUG_DETAIL
                Log($"Micro writes AIB {Numeric.Num2Str(value)} but ACCP is IDLE - AIBF stays set (5.3.9 hang)");
#endif
                _aib = value;
                _aibf = true;
                return;
            }

            _aib = value;
            _aibf = true;

            // When a microword CPU drives the access module, the microcode signals command-vs-data by
            // the ACCPTRAP modus bit (set via D,SPEC,MOD, exposed as AccessModule.AccpTrap). Track it
            // EXACTLY (both ways): a set keeps a microcode ACCP command in command mode (answered via
            // AOB) so it does not get forwarded to the octobus and hang in ACCP_WAITI; a CLEAR lets the
            // microcode forward a real octobus frame again.
            //
            // The old code (e7a29f867) was SET-ONLY - it never cleared _accpTrap. Root-caused
            // 2026-08-11: once the microcode raised ACCPTRAP for an early ACCP command it could NEVER
            // forward a frame again, so the microcode's GIVEINT answer-completion frame (the same
            // interrupt IServicerHost.AnswerWritten sends) was forced into command mode and never
            // reached the ND-100. SINTRAN activated once (X5ACT:=0), the microcode serviced + answered
            // but the completion never arrived, so SINTRAN waited forever and the microcode idled - the
            // "0o104 spin". The live modus bit is authoritative, so mirror it exactly.
            if (_access != null)
                _accpTrap = _access.AccpTrap;

            if (_kicksEnabled && !_accpTrap)
            {
                // Direct octobus forwarding
                MicroAibForwardCount++;
                if (MicroAibForwardCount <= 12 && _accpExchangeLog.Count < ACCP_EXCHANGE_LOG_CAP)
                    _accpExchangeLog.Add($"MICRO-AIB-FWD #{MicroAibForwardCount} value=0x{value:X4} (kicks on, ACCPTRAP clear -> octobus, NOT answered)");
#if DEBUG_DETAIL
                Log($"Micro writes AIB {Numeric.Num2Str(value)} - forwarded DIRECTLY to octobus (kicks enabled, ACCPTRAP clear)");
#endif
                if (Fabric != null)
                    Fabric.SendFrame(StationNumber, value);

                // ACCP has consumed the word (RAIBF)
                _aibf = false;
                return;
            }

            // ACCP command mode (chapter 5.3.7)
            MicroAibCommandCount++;
            if (MicroAibCommandCount <= 12 && _accpExchangeLog.Count < ACCP_EXCHANGE_LOG_CAP)
                _accpExchangeLog.Add($"MICRO-AIB-CMD #{MicroAibCommandCount} value=0x{value:X4} (command mode -> answered via AOB)");
#if DEBUG_DETAIL
            Log($"Micro writes AIB {Numeric.Num2Str(value)} - ACCP command mode (kicksEnabled={_kicksEnabled}, ACCPTRAP={_accpTrap})");
#endif
            ExecuteAccpMicroCommand(value);
            _aibf = false;
        }

        /// <summary>DIAGNOSTIC: microcode AIB writes routed to the octobus (kicks on + ACCPTRAP clear).</summary>
        public long MicroAibForwardCount;
        /// <summary>DIAGNOSTIC: microcode AIB writes answered as ACCP commands (ACCPTRAP set or kicks off).</summary>
        public long MicroAibCommandCount;

        /// <summary>
        /// Execute an ACCP command issued by the microprogram (commands 1-3).
        /// Replies are loaded into AOB WITHOUT ATRAP (synchronous answer).
        /// </summary>
        private void ExecuteAccpMicroCommand(ushort command)
        {
#if DEBUG_DETAIL
            Log($"ACCP micro-command {command}: {(AccpMicroCommand)command}");
#endif
            switch ((AccpMicroCommand)command)
            {
                case AccpMicroCommand.GetSystemParameters:
                    // Three 16-bit transfers (chapter 5.3.7 command 1)
                    LoadAob(SystemParameters[0], atrap: false, omess: false);
                    LoadAob(SystemParameters[1], atrap: false, omess: false);
                    LoadAob(SystemParameters[2], atrap: false, omess: false);
                    break;

                case AccpMicroCommand.GetStatus:
                    // ASTS then BADAP status (chapter 5.3.7 command 2)
                    LoadAob(AccpStatus, atrap: false, omess: false);
                    LoadAob(BadapStatus, atrap: false, omess: false);
                    break;

                case AccpMicroCommand.GetCpuTypeAndModel:
                    // CPU type bits 6-4, model bits 3-0 (chapter 5.3.7 command 3)
                    LoadAob(CpuTypeAndModel, atrap: false, omess: false);
                    break;

                default:
                    // Unknown command - real ACCP behaviour unverified; ignored
                    break;
            }
        }

        /// <summary>
        /// Interpret a completed multibyte message to OMD 3 (the ACCP command
        /// library, ND-05.020.01 ch. 5.3.10-5.3.11).
        ///
        /// Message layout on the wire (Appendix 2 section 2.9, protocol v5):
        ///   byte 0   = source OMD (the sender's OMD for the reply)
        ///   byte 1   = number of bytes in the body
        ///   byte 2.. = body; body[0] is the command code (MCOMMAND high byte,
        ///              NPL idiom "CMxxx SHZ 10 =: X.MCOMMAND")
        ///
        /// CONFIRMED 2026-07-28 from two further, independent directions - three
        /// sources now agree on this same [own OMD][length][body] header, none of
        /// them derived from the others:
        ///   1. This one: Appendix 2 section 2.9 of the protocol manual (documentation).
        ///   2. The ACCP's own 68000 firmware (octo.bin), read at TWO consumers that
        ///      index the receive buffer identically - MFCRECEIVE @0x14B4 and the
        ///      "Unexpected multibyte message" printer @0x9B98. There the own-cmd
        ///      byte and the length byte land at buffer data bytes 3 and 4, with the
        ///      body from byte 5 (bytes 0-1 hold the split START frame, byte 2 is
        ///      still unidentified).
        ///   3. A live capture of the ACCP's MFbus presence scan off the emulated
        ///      wire: 6 frames per station decoding as SOMB, 05, 02, 03, station, EOMB
        ///      - i.e. own-OMD 5, length 2, two body bytes.
        /// Full working:
        ///   E:\Dev\Ronny\NDInsight\SINTRAN\ND5000\OCTOBUS-OBCON-PROTOCOL-AND-ACCP-DRIVER-2026-07-27.md
        ///   sections 1a, 1b and 4y.
        ///
        /// NOTE the two vocabularies are SEPARATE. The command table below is what
        /// the ACCP RECEIVES on OMD 3 (lowest code 015B). The 0x03 the ACCP SENDS in
        /// its scan is a body byte on OMD 5, addressed to an MFbus controller - a
        /// different direction and a different OMD, so this table does not decode it.
        /// Do not read 0x03 against these names.
        ///
        /// Implemented commands (each NPL-verified at its call site):
        /// - CMCPURES (071B): "Reset CPU" - resets the ND-5000 CPU, NOT the ACCP
        ///   (XRS5CPU, MP-P2-N500.NPL:3328-3341; manual CPURES ch. 5.3.49)
        /// - CMSYSPAR (016B): LOAD SYSTEM PARAMETERS - stores the parameter bytes
        ///   the microprogram later fetches with micro-command 1
        ///   (CON5IDENT, MP-P2-N500.NPL:3600-3634; manual LSYSPAR ch. 5.3.13)
        /// Other commands are stored in LastAccpMessage only (library not modelled).
        /// </summary>
        private void ExecuteAccpMultibyteCommand(byte[] message)
        {
            // Need at least source OMD + byte count + one body byte
            if (message.Length < 3)
                return;

            byte command = message[2];

            // Diagnostic: record the inbound command (whole body) so the harness can
            // see EVERY OMD-3 command SINTRAN's swapper/loader sends during CS-load -
            // including any CPU type/model read that gates "Wrong microprogram".
            RecordAccpExchange(outbound: false, omd: message.Length > 0 ? message[0] : 3,
                payload: message, note: "cmd=" + AccpCommandName(command));

            // THE REAL ACCP'S GUARDS RUN FIRST (2026-09-18). Before this, every command was acked
            // whatever state the card was in. The real firmware refuses commands by state - "no
            // parameter pointer", "illegal while the microprogram is running", "illegal while kicks
            // are enabled", "microprogram not started", "no such command" - and SINTRAN's bring-up
            // reads those refusals. The rule table is measured on the real ND-324716 image; see
            // AccpCommandGuards. A refused command has NO side effect, exactly as on the card.
            // LOCSD 0x14 and DCSD 0x16 read their parameters BEFORE the guards (measured): short
            // means no reply, even in a state where the full message would be refused.
            if (RealAccpGuards && AccpCommandGuards.LengthIsCheckedBeforeGuards(command)
                && message.Length - 3 < AccpCommandGuards.MinimumParameterBytes(command))
            {
                AppendAccpDiagnostic(
                    $"ACCP command 0x{command:X2} dropped before the guards: {message.Length - 3} parameter byte(s)");
                return;
            }

            if (RealAccpGuards)
            {
                int verdict = AccpCommandGuards.Evaluate(command, new AccpGuardState(
                    _microprogramRunning, _systemParametersGiven, _accpParameterPointerSet, _kicksEnabled));
                if (verdict != AccpCommandGuards.Accepted)
                {
                    // Keep the VPARP instrument truthful: the guard now answers before
                    // SendVparpEcho gets the chance to write this line itself.
                    if (command == 0x12)
                    {
                        LastVparpDebug = $"VPARP: refused by the ACCP guards -> Messnak {verdict}";
                        AppendAccpDiagnostic(LastVparpDebug);
                    }
                    SendAccpMessnak(message[0], unchecked((byte)verdict),
                                    shortForm: AccpCommandGuards.NakIsShortForm(verdict));
                    return;
                }
            }

            // A TOO-SHORT MESSAGE GETS NO REPLY AND DOES NOTHING - measured on the real firmware
            // (parameter-length sweep). The guards above come first because the card tests them
            // first: a bare STARTMIC while running still naks -1. message = [srcOMD, count,
            // command, parameters...], so the parameter count is Length - 3.
            if (RealAccpGuards && message.Length - 3 < AccpCommandGuards.MinimumParameterBytes(command))
            {
                AppendAccpDiagnostic(
                    $"ACCP command 0x{command:X2} dropped: {message.Length - 3} parameter byte(s), "
                    + $"the real card needs {AccpCommandGuards.MinimumParameterBytes(command)} and sends no reply");
                return;
            }

            if (command == 0x0E)
                _systemParametersGiven = true;   // firmware cell 0x1143A6

            if (command == 0x39)
            {
                // CMCPURES = 071 octal: reset the ND-5000 CPU (not the ACCP state)
#if DEBUG_DETAIL
                Log("ACCP multibyte CMCPURES (071B): resetting ND-5000 CPU");
#endif
                ResetCpuToIdle(); // reset AND re-park on IDLE (see ResetCpuToIdle - functional _cpu only)
                _microprogramRunning = false; // a CPU reset stops the microprogram
                // MEASURED on the real firmware (state matrix, S4): CPURES also clears the
                // kicks-enabled cell 0x1143B6, 0001 -> 0000, in the same command.
                if (RealAccpGuards)
                    DisableKicks();
                // ResetCpuToIdle re-parks the FUNCTIONAL CpuND500; the microword tick loop needs its
                // own park (invariant: stopped microprogram => parked loop). No-op on the functional path.
                _microcodeAdapter?.ParkOnIdle();
                SendAccpMessack(message.Length > 0 ? message[0] : 3); // Messack the reset on its srcOMD
                return;
            }

            if (command == 0x0E)
            {
#if DEBUG_DETAIL
                Log($"ACCP multibyte CMSYSPAR (016B): loading system parameters ({message.Length - 3} byte(s))");
#endif
                // CMSYSPAR = 016 octal: the command BYTE is followed by the three
                // LSYSPAR words the microprogram fetches with micro-command 1.
                //
                // THE LIVE MESSAGE DECIDES THE LAYOUT (2026-09-09, ND5000UC run675):
                //   IN omd=8 [08 07 0E 01 08 00 00 00 00] = srcOMD 8, count 7, then
                //   0E | 01 08 | 00 00 | 00 00 = one command byte + THREE words.
                // Seven bytes cannot be "a 16-bit MCOMMAND word + three words" (that
                // needs eight), so the 2026-08 reading of CON5IDENT - MCOMMAND =
                // CMSYSPAR<<8 | N100IDENT as one word, parameters from message[4] -
                // was wrong, and it left word 1 = 0x0800 with the ident byte dropped.
                // Word 1 is N100IDENT<<8 | 5OMDNO = 0x0108 here: the ND-100's octobus
                // STATION in the high byte, its receive OMD in the low byte.
                //
                // Why it matters: GIVEINT1 (025440-025441, raw word: constant 0x3F00,
                // no scaling - the listing's "IX/8" is the MARG/SCAL bit overlap)
                // builds the answer-interrupt frame as (word1 & 0x3F00) | 0x8001, i.e.
                // C + station<<8 + IDENT code 1. With 0x0108 that is 0x8101 = station 1
                // = the ND-100, exactly the value observed on the live machine. With the
                // message[4] packing the microword CPU built 0x8801 (station 8, nobody)
                // and every microcode-answered message went unannounced, while the C#
                // path only worked because AnswerWritten compensated with a ">> 3" that
                // the microcode does not do.
                int paramByteIndex = 3;
                for (int word = 0; word < SystemParameters.Length; word++)
                {
                    if (paramByteIndex >= message.Length)
                        break;

                    ushort value = (ushort)(message[paramByteIndex] << 8);
                    paramByteIndex++;
                    if (paramByteIndex < message.Length)
                    {
                        value |= message[paramByteIndex];
                        paramByteIndex++;
                    }
                    SystemParameters[word] = value;
                }

                // O1: capture LSYSPAR word 1 (= 5OMDNO<<8) - it addresses the
                // GIVEINT answer interrupt (see IServicerHost.AnswerWritten).
                LSysparWord1 = SystemParameters[0];

                // CPU-PRESENCE ACK [V CARVE-ANSWER-OCTOBUS-CPU-PRESENCE-2026-07-18.md]:
                // SINTRAN's "CPU present" = CPUAVAILABLE.5ALIVE, set ONLY by 5OMBREAD
                // (MP-P2-N500.NPL:3470) when the ND-100 receives a multibyte ACK from a
                // SAMSON station whose command/ETYPE word high byte = MFACK(0). @nd-500
                // runs CON5IDENT, which sends this CMSYSPAR then waits (GO I5OMBR) for
                // exactly that Ack; without it the ND-500 monitor prints
                // "No ND-500(0) CPU found". Consuming the CMSYSPAR is not enough - we
                // must answer. Reply on the S5 reply-to OMD (= 5OMDNO = body[4]), the
                // authoritative CMSYSPAR reply OMD per the presence carve.
                //
                // CORRECTED 2026-09-18 - REPLY ON THE REPLY-TO BYTE (message[0]), NOT ON S5.
                // Measured on the real ND-324716 firmware (AccpNd500MonStartupHandshakeTests): it
                // answers CMSYSPAR on the message's reply-to CMD like every other command. The two
                // only differ on the SECOND CMSYSPAR of @ND-500, which the ND-500 monitor sends
                // with reply-to OMD 9 (its own) while S5 still says 8 (5OMDNO). Answering that one
                // on OMD 8 left the monitor waiting on OMD 9 until its timer ran out, and it then
                // printed "ND-5000 timeout: ACCP was terminated; Microprogram has stopped".
                // S5 is still latched above (LSysparWord1) for the GIVEINT answer interrupt.
                SendAccpMessack(message.Length > 0 ? message[0] : 3);
                return;
            }

            // ---- ACCP commands that read/modify state [V CARVE-ANSWER-OCTOBUS-CSLOAD-MICROSTART-2026-07-18.md] ----
            int srcOmd = message.Length > 0 ? message[0] : 3;
            switch (command)
            {
                case 0x11: // LPARP (021B): Load Parameter Pointer = 4 bytes, MS byte first
                    if (message.Length >= 7)
                    {
                        _accpParameterPointer = ((uint)message[3] << 24) | ((uint)message[4] << 16)
                            | ((uint)message[5] << 8) | message[6];
                        _accpParameterPointerSet = true;
                    }
                    SendAccpMessack(srcOmd);
                    return;

                case 0x12: // VPARP (022B): Verify Parameter Pointer - echo memory[pointer]
                    SendVparpEcho(srcOmd);
                    return;

                case 0x1F: // ALIVE (037B): Alive check - Messack if running, Messnak-7 if not
                    if (_microprogramRunning)
                        SendAccpMessack(srcOmd);
                    else
                        SendAccpMessnak(srcOmd, errorCode: 7); // 7 = Not alive (microprogram stopped)
                    return;

                case 0x31: // ENKICK (061B) "enable kicks". This is the ACCP->microprogram handoff:
                    // afterwards the hardware-affecting ACCP commands are disabled and octobus
                    // traffic flows to/from the microprogram (manual ch. 5.3.47). A real ND-5000
                    // has been running its INIT since STAMIC0 and finishes it by reporting its
                    // model/version over the octobus; the ND-100 monitor is meanwhile sitting in a
                    // busy-wait that only an inbound octobus frame can break, so if we never send
                    // that report bring-up dies with "ND-500(0) timeout". Emit it here rather than
                    // on STAMIC0 because outbound AIB->octobus forwarding is itself gated on
                    // _kicksEnabled - real hardware races these two, we take the ordered choice.
                    // (ENKICK/DISKICK previously fell through to the blind Messack, so the
                    // EnableKicks/DisableKicks state was never driven from the command path at all.)
                    EnableKicks();
                    SendAccpMessack(srcOmd);
                    // By ENKICK the full control store is loaded (128x LCS0 done) and PATCHED, so
                    // START_MESS (word 026) now holds the real mailbox window offset. Take the mailbox
                    // base from it - the ACTUAL-CORRECT-WAY, exactly what the microcode does [reg §2.1e,
                    // Q-OCT-22 resolved 2026-07-21]. This replaces the 0xFFFF->0 sniff (which latched
                    // noise) as the mailbox locator.
                    ConfigureMailboxFromControlStore();
                    // NOTE 2026-07-20: the OCB 202B model/version report was tested (run3) to NOT be the
                    // loop driver - the real blocker was the never-walked mailbox, now addressed above.
                    if (_microprogramRunning)
                        SendMicroprogramModelReport();
                    return;

                // ---- commands that RETURN DATA, bytes as measured on the real ND-324716 firmware
                //      (state matrix 2026-09-18). Before this they all got the bare canned ack. ----
                case 0x28: // RASTS (050B): ack + the 16-bit ACCP status word.
                    if (RealFirmwareReplyShape)
                    {
                        SendAccpData(srcOmd, new byte[] { 0x00, AccpStatusHigh, AccpStatusLow }, "RASTS ack + ASTS");
                        return;
                    }
                    break;

                case 0x0D: // read back the three system-parameter words CMSYSPAR stored (no manual section).
                    if (RealFirmwareReplyShape)
                    {
                        byte[] back = new byte[1 + SystemParameters.Length * 2];
                        for (int w = 0; w < SystemParameters.Length; w++)
                        {
                            back[1 + w * 2] = (byte)(SystemParameters[w] >> 8);
                            back[2 + w * 2] = (byte)(SystemParameters[w] & 0xFF);
                        }
                        SendAccpData(srcOmd, back, "0x0D ack + system parameters");
                        return;
                    }
                    break;

                case 0x3D: // Read PROM Version (075B): ack + the 12 ASCII bytes "88.12. 5 I01".
                    if (RealFirmwareReplyShape)
                    {
                        SendAccpData(srcOmd, new byte[]
                        {
                            0x00, 0x38, 0x38, 0x2E, 0x31, 0x32, 0x2E, 0x20, 0x35, 0x20, 0x49, 0x30, 0x31,
                        }, "PROM version 88.12. 5 I01");
                        return;
                    }
                    break;

                case 0x10: // undocumented arm (020B): ack + 16 words from firmware RAM 0x114550, all zero
                           // on a card that has loaded nothing.
                    if (RealFirmwareReplyShape)
                    {
                        SendAccpData(srcOmd, new byte[33], "0x10 ack + 16 zero words");
                        return;
                    }
                    break;

                case 0x30: // RTEST (060B): read selftest status.
                    // REAL FIRMWARE SHAPE (measured 2026-09-18): ack byte + the 16-bit status word,
                    // three bytes. The status VALUE of a machine that passed its selftest is not
                    // measured (the bare firmware reports 0x877F with no CPU cards behind it), so
                    // this sends 0x0000 - the value the real firmware holds after CPURES clears it.
                    if (RealFirmwareReplyShape)
                    {
                        byte[] rtest = { 0x00, 0x00, 0x00 };
                        RecordAccpExchange(outbound: true, omd: srcOmd, payload: rtest, note: "RTEST ack + status 0x0000");
                        NoteAccpReply();
                        SendMultibyteMessage(Fabric, _accpMessage.Source, srcOmd, sourceOmd: 3, rtest);
                        return;
                    }
                    SendAccpMessack(srcOmd);
                    return;

                case 0x32: // DISKICK (062B) "disable kicks" - back to test/init mode.
                    DisableKicks();
                    SendAccpMessack(srcOmd);
                    return;

                case 0x36: // STAMIC0 (066B) "Start mic-prg. directly" [manual ND-05.017.01 A.3].
                           // THIS is how SINTRAN actually starts the microprogram after a CS-load - the
                           // observed bring-up sequence is
                           //   DISKICK, STOPMIC, CPURES, DISKICK, STOPMIC, LPARPNT, VERPAP,
                           //   128 x LCS0 + 4 x DUC0,  DISKICK, STOPMIC, STAMIC0, ENKICK
                           // i.e. STOPMIC clears the alive flag and STAMIC0 sets it again. It was
                           // previously unhandled (blind Messack), so the microprogram stayed "stopped"
                           // and the monitor's alive check timed out with "ND-500(0) timeout /
                           // Microprogram has stopped" even though the CS-load itself had succeeded.
                case 0x1D: // CONTMIC (035B) - continue
                case 0x1E: // RESTMIC (036B) - restart
                    _microprogramRunning = true;
                    // STARTING THE MICROPROGRAM ALSO LEAVES THE IDLE STATE (fix 2026-07-30, G10).
                    // _accpIdle was previously cleared ONLY by ContinueAccp (emergency 242B) and
                    // ResetStation (master clear), so it survived a restart: SINTRAN sends
                    // emergency 244B TERMINATE ACCP early in NORMAL bring-up (measured: after just
                    // 3 ACCP commands, ALL of them answered - it is not a timeout), then loads the
                    // control store and issues STAMIC0 to start the microprogram again. The flag
                    // stayed set for the rest of the run, so the HandleFrame guard
                    //     if (_accpIdle) { ... return null; }   // "keep ignoring kicks"
                    // silently dropped EVERY kick for the whole session - including the CLRKICK
                    // that stop-system needs, which is why X5CLR was never acknowledged and
                    // ST0PSYS fell into ERRFATAL.
                    //
                    // The contradiction that exposed it: the swapper demonstrably EXECUTES
                    // microcode (it allocates 7110B pages), yet the station still reported
                    // accpIdle=True at stop-system. _accpIdle means "microprogram stopped, ignore
                    // kicks" and _microprogramRunning means it is running - they describe the same
                    // state and must never disagree.
                    //
                    // Diag_SuppressAccpIdleClearOnMicroStart reproduces the PRE-FIX behaviour on
                    // purpose. It exists because the fixed build emits no 244B TERMINATE at all,
                    // so a clean capture cannot serve as evidence about 244B; the ACCP team asked
                    // for the 244B snapshot itself, and the only honest way to produce it is to
                    // put the defect back deliberately for one run rather than hand over a
                    // capture that does not contain what it is cited for. Default false - NEVER
                    // set this outside a diagnostic capture.
                    if (!Diag_SuppressAccpIdleClearOnMicroStart)
                        _accpIdle = false;
                    else
                        Log("DIAG: Diag_SuppressAccpIdleClearOnMicroStart set - NOT clearing "
                            + "_accpIdle on micro start (reproducing the pre-G10 defect)");
                    LoadMmsPointersFromControlStore();
                    // Task #16: source the 3RMICV MicroVersion / CpuParameter from the loaded control
                    // store (the microcode's CPU_READ composes them at INIT), instead of the servicer
                    // constructor defaults. The store is fully written by now (128x LCS0 precede
                    // STAMIC0). Operator config (Task #9) still wins - the derivation checks the
                    // *Explicit flags.
                    DeriveCpuIdentityFromControlStore();
                    // STAMIC0 (066B) STARTS the microprogram at its INIT vector - "a real ND-5000 has
                    // been running its INIT since STAMIC0" (see ENKICK comment / CPU_READ). Redirect the
                    // microword CPU to microword 0 (SAMSON reset, CS word 0) so INIT runs and populates
                    // the SRF comm block (srf[0x40F] from START_MESS). Without this the CPU stayed at the
                    // IDLE address it was parked on at attach, INIT never ran, the comm block was all-zero,
                    // and the idle poll could not locate the mailbox (measured: 0 MPM writes -> 3RMICV
                    // unanswered -> "ND-500(0) timeout"). CONTMIC(0x1D)/RESTMIC(0x1E) RESUME where stopped,
                    // so ONLY STAMIC0 redirects. The start microaddress is message[3..4] (observed 00 00 = 0).
                    if (command == 0x36 && _microcodeAdapter != null)
                    {
                        ushort startMic = (ushort)(message.Length > 4 ? ((message[3] << 8) | message[4]) : 0);
                        _microcodeAdapter.Cpu.State.Mpc = startMic;
                    }
                    // RESUME A STOP-HALTED CPU (fix 2026-08-23). A microword may set the STOP bit
                    // (field STOP = bit 43), which makes CpuND5000UC.Tick set State.Stopped and return
                    // BEFORE sequencing, so Mpc stays parked on the STOP word. That is a NORMAL,
                    // designed halt - the SEMICS diagnostics are built out of CHECKPOINT segments
                    // (labels CHP_1 000105, CHP_2 000152, ... in e.g. ALU-VERIFY-B00.LABE): the test
                    // runs one segment, halts on a STOP word, and the host then issues CONTMIC to run
                    // the next one.
                    //
                    // Until now NOTHING cleared State.Stopped on this path - repo-wide it was cleared
                    // only by the MON-call restart (ServiceMicrocodeOnClock, gated on
                    // _microcodeBridge.RestartPending) and by Nd5000CpuProcessBridge. So CONTMIC and
                    // RESTMIC set _microprogramRunning and woke the tick loop against a CPU that was
                    // still flagged stopped, the tick loop broke straight back out, and the diagnostic
                    // froze at its FIRST checkpoint forever. Worse, every later STAMIC0 was equally
                    // powerless, so the machine could not be restarted for the next test either.
                    // MEASURED before the fix: ALU-VERIFY-B00 executed exactly 2 microinstructions
                    // (its START at 0o100, then the STOP word at 0o101) and never advanced again -
                    // uTicks flat, stopped=1, Mpc pinned at 0o101, no test result ever produced.
                    // All three commands mean "run again" to the ND-5000, so all three must clear it:
                    // STAMIC0 has just re-seated Mpc above, CONTMIC/RESTMIC resume where they halted.
                    if (_microcodeAdapter != null && _microcodeAdapter.Cpu.State.Stopped != 0)
                        _microcodeAdapter.Cpu.State.Stopped = 0;
                    // FUNCTIONAL path (no microword adapter to run the real INIT): apply the HIGH-LEVEL
                    // SAMSON microcode-INIT replica, so the functional CpuND500 is left in the post-INIT
                    // architectural state and flagged "microcode running" - the high-level equivalent of
                    // the microcode's STARTMIC/INIT. The ACCP-OBSERVABLE identity + mailbox base are
                    // already established above (DeriveCpuIdentityFromControlStore) and at ENKICK
                    // (ConfigureMailboxFromControlStore); this sets the CPU-side post-INIT state. The
                    // measurement behind this (what INIT does, incl. the CPU_READ ACCP handshake) is in
                    // CpuND500.ApplyND5000InitState's remarks + MicrocodeStartupStateProbeTests.
                    // [#56 high-level startup replica 2026-08-23]
                    if (command == 0x36 && _microcodeAdapter == null && _cpu is CpuND500 funcCpu)
                        funcCpu.ApplyND5000InitState();
                    // Now that the microprogram is "running", release the microword tick loop that
                    // was parked through the CS-load window (real HW starts executing at STARTMIC).
                    // Null on the functional CpuND500 path - guarded inside WakeRunThread's owner.
                    _microcodeAdapter?.WakeRunThread();
                    SendAccpMessack(srcOmd);
                    return;

                case 0x1C: // STOPMIC (034B) - stop the microprogram
                    _microprogramRunning = false;
                    // Park the microword tick loop so the CPU is STOPPED across the CS-load DMA that
                    // follows (STOPMIC -> CMWWC... -> STARTMIC). Without this the free-running idle
                    // loop corrupts the store mid-load. No-op on the functional path (_microcodeAdapter null).
                    _microcodeAdapter?.ParkOnIdle();
                    SendAccpMessack(srcOmd);
                    return;

                case 0x13: // CMWWC (023B): control-store WRITE-word-count DMA pulse. The real ACCP
                    // DMAs N microwords from the MPM staging block (at the LPARP pointer) into the
                    // control store at the param-block CS address, once per page (128 pulses =
                    // 16384 microwords = 256KB). We model the control store so SINTRAN's
                    // ND-100-side READ-BACK checksum (JRWCS @030-S3SM5:045771 sums the words it
                    // reads back) is self-consistent. We do NOT emulate microcode - we just
                    // round-trip the microword pages MPM->store [carve CS-load-CHECKSUM 2026-07-19].
                    ServiceControlStoreWrite();
                    SendAccpMessack(srcOmd);
                    return;

                case 0x15: // CMRWC (025B): control-store READ-word-count DMA pulse. The real ACCP
                    // DMAs N microwords from the control store back into the MPM buffer at the
                    // pointer, which JRWCS then reads and sums. Echo the stored microwords so
                    // read-back == what was written -> the ND-100 checksum matches -> CS-load
                    // succeeds and bring-up proceeds to STARTMIC + X5ACT/3START activation.
                    ServiceControlStoreReadback();
                    SendAccpMessack(srcOmd);
                    return;
            }

            // EVERY other OMD-3 ACCP command (RTEST/CMRSE 060B self-test poll, LOCSD/LOCSM
            // control-store load, ENKICK/DISKICK, ...) gets a canned Messack on its srcOMD
            // [V CARVE-ANSWER-OCTOBUS-ACCP-SELFTEST-CSLOAD-2026-07-18.md]. The hard rule:
            // never consume an OMD-3 command without replying on its srcOMD - a status-0
            // Messack passes the self-test poll ("selftest OK") and acks each CS-load
            // message. We model neither the 68000 self-test nor the CS checksum.
            // LastAccpMessage still holds the raw command for inspection.
            SendAccpMessack(srcOmd);
#if DEBUG_DETAIL
            Log($"ACCP multibyte command {Numeric.Num2Str(command)}: canned Messack on srcOMD {(message.Length > 0 ? message[0] : 0)}");
#endif
        }

        /// <summary>
        /// Send a canned ACCP Messack (status = OK) to the ND-100 on <paramref name="replyOmd"/>.
        ///
        /// Per the carves (CARVE-ANSWER-OCTOBUS-ACCP-SELFTEST-CSLOAD-2026-07-18.md +
        /// CARVE-ANSWER-OCTOBUS-CPU-PRESENCE-2026-07-18.md) the ACCP command library
        /// answers EVERY OMD-3 command with a multibyte Messack whose leading status /
        /// ETYPE high byte = MFACK(0). The same all-zero reply satisfies:
        ///  - the CMSYSPAR presence ACK (sets CPUAVAILABLE.5ALIVE in 5OMBREAD, MP-P2-N500.NPL:3470),
        ///  - the RTEST/CMRSE 060B self-test poll ("2-byte self-test status = 0 = OK", §5.3.54),
        ///  - each LOCSD/LOCSM control-store-load message (§5.3.17/18), and
        ///  - the post-terminate CMALI 037B alive-check (§5.3.26).
        /// The wire body is [srcOMD, count, payload...]; the requester reads the status/
        /// ETYPE from the first payload word, so payload[0] (its high byte) must be
        /// MFACK = 0. The fabric stamps OUR station (70B) as the source, which SINTRAN
        /// verifies is in FN5DEST..LN5DEST.
        /// </summary>
        /// <param name="replyOmd">Reply-to OMD: the command's srcOMD (body[0]) for most
        /// commands, or the CMSYSPAR S5 field (body[4] = 5OMDNO) for the presence ACK.</param>
        /// <summary>
        /// Send the microprogram's model/version report to the ND-100 as a TRAP_OCBM multibyte,
        /// which is what a real ND-5000 does at the end of its post-STAMIC0 INIT sequence
        /// (CPU_READ @017130 validates model+version, then CPU_AVAIL @017266 / CPU_UNAVA1 @017276
        /// -> CPU_MESSAGE @017301 -> TRAP_OCBM @016727) [V MICRO-5800-B30.md].
        ///
        /// Wire format [V manual ND-05.017.01 "Multibyte Message Description"]:
        ///   FaultType 202B (0x82) = NotFatal, 203B (0x83) = Fatal, both 6 bytes total;
        ///   NumberOfBytes = MessageBody + 2, where the 2 are FaultType + ErrorReporter;
        ///   ErrorReporter 1 = MicroProgram; MessageBody = Current CPUModel (1B),
        ///   My CPUModel (1B), MicroprogramVersion (2B); SourceCmd = 4.
        /// The manual labels BOTH codes "Wrong microprogram" - that is a naming artefact. It is
        /// one model/version report: NotFatal(202B) means the model matched and the version was
        /// in range ("CPU available"), Fatal(203B) means it did not. We therefore MUST send 202B
        /// with matching models, or SINTRAN prints "Wrong microprogram" again.
        ///
        /// "Current CPUModel" (what the ACCP/backplane reports) and "My CPUModel" (word 7 of the
        /// loaded control store) are both taken from the image we modelled as loaded, so they are
        /// equal by construction and the version is necessarily inside its own model's window
        /// [V CARVE-ANSWER-OCTOBUS-WRONG-MICROPROGRAM-2026-07-19.md]. Addressed to SINTRAN's
        /// receive OMD (5OMDNO = LSYSPAR word 1 &gt;&gt; 8) exactly like the GIVEINT answer word;
        /// 5OMBREAD (MP-P2-N500.NPL:3459-3511) decodes it and sets 5ALIVE.
        /// </summary>
        /// <summary>
        /// Trace how the CPU model we hand the ACCP was derived from the loaded control store.
        /// Enabled with DEBUGTRACE 2 (Logger.LogLevel.Device) like all other station tracing.
        ///
        /// THE MODEL BYTE IS TWO PACKED FIELDS, NOT A CHARACTER. Authoritative layout from
        /// ND-60230-5-EN SINTRAN III Release Information K-version, Function 156a WRSYSINFO
        /// (the "ND-500 CPU and Microprogram version" INTEGER4):
        ///     bits  0-15  microprogram version
        ///     bits 16-19  CPU MODEL digit: 2=5200, 4=5400, 5=5500, 6=5600, 7=5700, 8=5800
        ///     bits 20-21  CPU TYPE:        1=5200, 2=5400/5500/5600/5700, 3=5800
        /// The model byte we report is exactly (INTEGER4 >> 16) &amp; 0x3F, i.e.
        ///     bits 0-3 = model digit, bits 4-5 = CPU type.
        /// So 0x38 = type 3, digit 8 = ND-5800.
        ///
        /// **0x38 IS NOT ASCII '8', despite being the same byte value.** The collision is exact
        /// and dangerous: ASCII '0'-'9' are 0x30-0x39, and CPU type 3 puts 0b11 in precisely the
        /// bits where ASCII's 0x30 marker sits, so EVERY type-3 model (5800, 5900) reads as a
        /// plausible ASCII digit. A type-2 machine would report 0x24/0x25/0x27 and the ASCII
        /// reading would collapse immediately. Do not treat this byte as text.
        ///
        /// The ACCP's own CMD-5 discovery reply uses a DIFFERENT encoding - content byte 1 is the
        /// bare digit (8 for ND-5800) and the firmware computes model = 0x5000 | (byte1 &lt;&lt; 8).
        /// Feeding our packed 0x38 into that formula yields 0x7800, which is not a model. The two
        /// encodings must be converted, never plumbed together:
        ///     their digit = ourByte &amp; 0x0F;    ourByte = (type &lt;&lt; 4) | digit
        ///
        /// The ACCP does not accept an arbitrary digit: it derives the CPU TYPE from its signature
        /// matrix at 0x00114550 and rejects any digit outside that type's set. Accepted sets, from
        /// the ACCP firmware carve [V ANSWERS-TO-ND5000-TEAM-2026-07-30.md section 2, ND-324716 /
        /// PCB 5616 firmware] - note they line up exactly with the WRSYSINFO CPU-type field, which
        /// is what tells us their "class" and ND's "CPU type" are the same thing:
        ///     type 1 -> 0x5200
        ///     type 2 -> 0x5400, 0x5500, 0x5700   (WRSYSINFO also lists 5600 in this type)
        ///     type 3 -> 0x5800, 0x5900           (WRSYSINFO predates 5900 and omits it)
        /// With the signature matrix reading zero the type is 3, which is WHY ND-5800 is the only
        /// value that currently passes - it is forced by the image, not chosen by us.
        /// </summary>
        /// <param name="cpuModel">The packed model byte taken from control-store word 7.</param>
        /// <param name="version">The microprogram version from control-store word 1 (LARG).</param>
        private void LogCpuModelDerivation(byte cpuModel, ushort version)
        {
            // WRSYSINFO field split: bits 4-5 = CPU type, bits 0-3 = model digit. Masking the type
            // to 2 bits rather than taking the high nibble is deliberate - bits 6-7 are not part
            // of the field, so a nibble read would silently fold them in if they were ever set.
            int cpuType = (cpuModel >> 4) & 0x03;      // bits 4-5 = CPU type
            int modelDigit = cpuModel & 0x0F;          // bits 0-3 = model digit (ND-5<digit>00)

            // What this CPU type will accept, so a mismatch is visible in the log itself rather
            // than only as a downstream "Wrong microprogram".
            string accepted;
            switch (cpuType)
            {
                case 1: accepted = "5200"; break;
                case 2: accepted = "5400, 5500, 5600, 5700"; break;
                case 3: accepted = "5800, 5900"; break;
                default: accepted = "UNKNOWN TYPE - not in the carved table (1-3)"; break;
            }

            Log($"CPU MODEL derivation: control-store word 7 last halfword = 0x{_controlStore![7 * 8 + 7]:X4}"
                + $" -> model byte 0x{cpuModel:X2} = CPU type {cpuType} (bits 4-5), model digit"
                + $" {modelDigit} (bits 0-3) -> ND-5{modelDigit}00. Type {cpuType} accepts: {accepted}.");
            // The bare digit is what the ACCP's CMD-5 discovery encoding carries. Print it next to
            // the packed byte so nobody ever plumbs 0x38 into model = 0x5000 | (byte << 8), which
            // would produce 0x7800 - not a model, and refused by the type check.
            Log($"CPU MODEL derivation: bare digit for the ACCP CMD-5 encoding = 0x{modelDigit:X2}"
                + $" (model = 0x5000 | (0x{modelDigit:X2} << 8) = 0x{0x5000 | (modelDigit << 8):X4})."
                + " NOTE the packed byte 0x38 is NOT ASCII '8' even though the values coincide.");
            Log($"CPU MODEL derivation: control-store word 1 last halfword = 0x{_controlStore[1 * 8 + 7]:X4}"
                + $" -> microprogram version 0x{version:X4}.");
            Log($"CPU MODEL derivation: reporting Current=0x{cpuModel:X2} My=0x{cpuModel:X2}"
                + " (equal by construction - both read from the SAME loaded image, so they cannot"
                + " disagree and the version is necessarily inside its own model's window).");

            // A zero model byte means we are reporting a model out of an image we never loaded.
            // Say so loudly rather than letting SINTRAN report the confusing EWRON instead.
            if (cpuModel == 0)
                Log("CPU MODEL derivation: WARNING - model byte is 0x00. The control store"
                    + " appears not to be loaded (or word 7 is not where we think). SINTRAN will"
                    + " answer this with 'Wrong microprogram' (EWRON).");

            // ALSO put it in the exchange log, so a capture handed to the ACCP team shows WHERE
            // the model digit came from and not merely which byte went on the wire. Their side
            // cross-checks this exact digit, so the derivation is the useful half.
            if (_accpExchangeLog.Count < ACCP_EXCHANGE_LOG_CAP)
                _accpExchangeLog.Add(
                    $"CPUMODEL-DERIV csWord7=0x{_controlStore[7 * 8 + 7]:X4} packedModel=0x{cpuModel:X2}"
                    + $" cpuType={cpuType}(bits4-5) modelDigit={modelDigit}(bits0-3) (ND-5{modelDigit}00)"
                    + $" accepts=[{accepted}] bareDigitForCmd5=0x{modelDigit:X2} NOT-ASCII"
                    + $" csWord1=0x{_controlStore[1 * 8 + 7]:X4} version=0x{version:X4}");
        }

        private void SendMicroprogramModelReport()
        {
            if (Fabric == null || !HaveControlStore)
                return;

            // Read model + version out of the control store we modelled as loaded, rather than
            // hardcoding them - that way "Current" and "My" cannot disagree and the version is
            // necessarily inside its own model's window. Word N of the image is microword N
            // (word 7 = bytes 0x70-0x7F); each microword is 8 halfwords and both fields sit in
            // the LAST halfword (byte offsets 14-15) [V docs\MC\README.md:54-98, 4-image diff].
            // Measured on the loaded 5800-B30 image, last halfword per word 0..9:
            //   2E9A 2E9A 0000 4800 0000 0000 0000 0038 0000 0000
            // i.e. word 1 = 0x2E9A (LARG version), word 7 = 0x0038 (packed type 3, model 8).
            ushort version = ReadCsHalfword(1, 7);                  // word 1 = LARG     -> 0x2E9A for 5800-B30
            byte cpuModel = (byte)(ReadCsHalfword(7, 7) & 0xFF);    // word 7 = CPUMODEL -> 0x38 for 5800

            // TRACE THE DERIVATION, not just the result. The model byte is the single value the
            // ACCP cross-checks and the only thing standing between us and "Wrong microprogram"
            // (EWRON), and it is DERIVED from the loaded control-store image rather than chosen -
            // so a wrong image silently produces a wrong model. Printing the raw halfwords next
            // to the decoded class/digit makes "which image did we actually load" answerable from
            // a log instead of a debugger. Costs nothing: Log() is gated on DEBUGTRACE 2.
            LogCpuModelDerivation(cpuModel, version);

            byte[] report = new byte[]
            {
                0x82,       // FaultType 202B - NotFatal model/version report ("CPU available")
                0x01,       // ErrorReporter = 1 (MicroProgram)
                cpuModel,   // Current CPUModel (ACCP/backplane side)
                cpuModel,   // My CPUModel (loaded CS word 7) - equal by construction
                (byte)(version >> 8),
                (byte)(version & 0xFF),
            };

            int destOmd = (LSysparWord1 >> 8) & 0x3F; // 5OMDNO - runtime-allocated, never hardcode
            RecordAccpExchange(outbound: true, omd: destOmd, payload: report,
                note: $"TRAP_OCBM 202B model/version report (model=0x{cpuModel:X2} version=0x{version:X4})");
            NoteAccpReply();
            SendMultibyteMessage(Fabric, _accpMessage.Source, destOmd, sourceOmd: 4, report);
        }

        /// <summary>
        /// High byte of the ACCP status word (ASTS) as the real firmware reports it. Measured
        /// <c>10 11</c> in RASTS and in the tail of every Messnak, in all five matrix states - with
        /// no ND-5000 CPU cards behind the card. What it reads on a machine with a live CPU is
        /// NOT measured, so this is a constant and not a computed value.
        /// </summary>
        private const byte AccpStatusHigh = 0x10;

        /// <summary>Low byte of the ACCP status word. See <see cref="AccpStatusHigh"/>.</summary>
        private const byte AccpStatusLow = 0x11;

        /// <summary>
        /// Send an ACCP reply that carries data: <paramref name="payload"/> byte 0 is the ack
        /// (0x00), the rest is the returned data, exactly as it goes on the wire.
        /// </summary>
        /// <param name="replyOmd">The command's source OMD - where the real firmware answers.</param>
        /// <param name="payload">Ack byte followed by the data bytes.</param>
        /// <param name="note">Text for the ACCP exchange log.</param>
        private void SendAccpData(int replyOmd, byte[] payload, string note)
        {
            if (Fabric == null)
                return;

            RecordAccpExchange(outbound: true, omd: replyOmd, payload: payload, note: note);
            NoteAccpReply();
            SendMultibyteMessage(Fabric, _accpMessage.Source, replyOmd, sourceOmd: 3, payload);
        }

        private void SendAccpMessack(int replyOmd)
        {
            if (Fabric == null)
                return;

            // Messack payload: an all-zero status word (leading byte 0 = CMACK/MFACK =
            // "OK / alive / self-test passed"). We model neither the 68000 self-test nor
            // the control-store checksum - a status-0 Messack is all SINTRAN observes.
            byte[] messack = new byte[] { 0x00, 0x00 };

            // REAL FIRMWARE SHAPE (measured 2026-09-18, AccpNd500MonStartupHandshakeTests): the
            // ND-324716 firmware acks with ONE byte, 0x00. Off by default - see RealFirmwareReplyShape.
            if (RealFirmwareReplyShape)
                messack = new byte[] { 0x00 };

            // Reply to the command's sender (the ND-100). Our reply source OMD = OMDACCP(3).
            RecordAccpExchange(outbound: true, omd: replyOmd, payload: messack, note: "Messack(status 0)");
            NoteAccpReply();
            SendMultibyteMessage(Fabric, _accpMessage.Source, replyOmd, sourceOmd: 3, messack);
        }

        /// <summary>
        /// VPARP (022B / §5.3.16): the ACCP reads the 32-bit word SINTRAN wrote into the
        /// MFbus parameter area at the LPARP pointer and echoes it in a Messack, so
        /// SINTRAN can verify the two sides agree on the parameter-area address. This is a
        /// pure echo of shared MPM memory - the ONE ACCP command a canned answer cannot
        /// pass ("Verification of ACCP parameter pointer failed"). If no pointer was
        /// loaded, reply Messnak 1 (no parameter pointer).
        /// </summary>
        /// <summary>Diagnostic snapshot of the last VPARP echo (pointer + candidate reads),
        /// so the boot harness can pin the pointer→MPM address scaling (carve §4 OPEN).</summary>
        public string LastVparpDebug { get; private set; } = "";

        // ND 32-bit double read - delegates to the shared MpmWindow double so the
        // big-endian order has ONE definition (no copied (hi<<16)|lo).
        private uint ReadMpm32(uint byteAddr) => _mpm.ReadDouble(byteAddr);

        /// <summary>
        /// The 32-bit pattern SINTRAN writes into the parameter area before VPARP.
        /// </summary>
        /// <remarks>
        /// Carved from SINTRAN's own ND-500 System Monitor (segment 030-S3SM5, base 40000B).
        /// The CS-load sequencer at 052262 loads the pair and calls VPARP @045531:
        ///  - 052262 <c>LDA 24</c> -> A := 115511B, 052263 <c>RADD CLD SA DD</c> -> D := A.
        ///  - 052264 <c>LDA 23</c> -> A := 062626B. Then 052265 calls VPARP.
        /// On return it compares 052270 <c>SKP IF DD EQL ST</c> (D vs 115511B) and 052273
        /// <c>SKP IF DA UEQ ST</c> (A vs 062626B); either mismatch falls to 052275
        /// <c>LDA 14</c> = 002174B - error 2174B "Verification of ACCP parameter pointer
        /// failed". So the wire value is A:D = 062626B:115511B = 0x6596_9B49, high word first.
        /// </remarks>
        public const uint VparpTestPattern = 0x65969B49;

        /// <summary>
        /// Search the whole MPM window for <see cref="VparpTestPattern"/> and report every hit.
        /// </summary>
        /// <param name="expectedAt">
        /// The address the LPARP pointer resolved to, so each hit can be reported as a delta.
        /// </param>
        /// <returns>
        /// A short text naming each hit address and its distance from <paramref name="expectedAt"/>.
        /// </returns>
        /// <remarks>
        /// The delta IS the diagnosis. SINTRAN computes the pointer it sends as
        /// <c>2*(paramWordAddress) - ADRZERO_page*2048</c> (S3SM5 052250-052257: the base
        /// double from CPUDESC+21, +16 words, shifted left 6, minus the page cell at B-5,
        /// shifted right 5). We resolve it as <c>_mpm.Start + pointer</c>, which is only the
        /// same address when <c>ADRZERO_page*2048 == _mpm.Start</c>. A non-zero delta here
        /// means the pack's ADRZERO does not match our hardcoded window base, and names the
        /// exact correction.
        /// </remarks>
        private string HuntVparpPattern(uint expectedAt)
        {
            if (!_mpm.IsConfigured || _mpm.Size == 0)
                return "window not configured";

            ushort hi = (ushort)(VparpTestPattern >> 16);
            ushort lo = unchecked((ushort)VparpTestPattern);
            var sb = new System.Text.StringBuilder(160);
            int hits = 0;
            uint end = _mpm.Start + _mpm.Size - 4;
            for (uint a = _mpm.Start; a < end; a += 2)
            {
                if (_mpm.ReadWord(a) != hi || _mpm.ReadWord(a + 2) != lo)
                    continue;
                hits++;
                if (hits > 6)
                    continue;
                if (sb.Length != 0) sb.Append(" | ");
                long delta = (long)a - expectedAt;
                sb.Append("0x").Append(a.ToString("X8"))
                  .Append(" delta=").Append(delta >= 0 ? "+" : "-")
                  .Append("0x").Append(System.Math.Abs(delta).ToString("X"));
            }
            if (hits == 0)
                return "pattern 0x65969B49 NOT ANYWHERE IN THE WINDOW - SINTRAN's write did not reach this RAM";
            return sb.Append("  (hits=").Append(hits).Append(')').ToString();
        }

        // How many VPARP calls still get the expensive whole-window survey below.
        private int _vparpSurveysLeft = 4;

        /// <summary>
        /// Survey the WHOLE MPM window for non-zero words and describe where they are.
        /// </summary>
        /// <returns>
        /// A short text listing the first few non-zero runs as
        /// <c>0xADDR..0xADDR(n words) first=XXXX</c>, or a note that the window is all zero.
        /// </returns>
        /// <remarks>
        /// This exists because the VPARP echo reads zero and there are two completely
        /// different reasons it can: the pointer scaling is wrong (SINTRAN's test word is
        /// in the window but at another address), or SINTRAN never reaches this RAM at all
        /// (the window is not where SINTRAN's parameter area lives). A survey separates
        /// them in one run - a targeted read of either candidate cell can only ever confirm
        /// or deny the cell you already guessed, and cannot show the address you did not
        /// think of. See global rule 0b.
        /// </remarks>
        private string SurveyNonZeroWindow()
        {
            if (!_mpm.IsConfigured || _mpm.Size == 0)
                return "window not configured";

            var sb = new System.Text.StringBuilder(200);
            int runs = 0;
            uint end = _mpm.Start + _mpm.Size;
            uint a = _mpm.Start;
            uint totalNonZero = 0;
            while (a + 1 < end)
            {
                ushort w = _mpm.ReadWord(a);
                if (w == 0) { a += 2; continue; }

                uint runStart = a;
                ushort first = w;
                uint zeroGap = 0;
                // Walk forward, tolerating short zero gaps so one region reads as one run.
                while (a + 1 < end && zeroGap < 64)
                {
                    ushort v = _mpm.ReadWord(a);
                    if (v == 0) { zeroGap += 2; }
                    else { zeroGap = 0; totalNonZero += 2; }
                    a += 2;
                }
                if (runs < 8)
                {
                    if (runs != 0) sb.Append(" | ");
                    sb.Append("0x").Append(runStart.ToString("X8"))
                      .Append("..0x").Append((a - 2).ToString("X8"))
                      .Append(" first=").Append(first.ToString("X4"));
                }
                runs++;
            }
            if (runs == 0)
                return "WHOLE WINDOW IS ZERO - SINTRAN never wrote into this RAM";
            sb.Append("  (runs=").Append(runs).Append(", nonzeroBytes=").Append(totalNonZero).Append(')');
            return sb.ToString();
        }

        /// <summary>
        /// Work out ADRZERO from the test word SINTRAN wrote, and remember it.
        /// </summary>
        /// <param name="pointer">
        /// The pointer LPARP delivered, an ND-500-relative byte offset.
        /// </param>
        /// <returns>
        /// True when a new base was established, false when nothing usable was found.
        /// </returns>
        /// <remarks>
        /// <para><b>Why calibrate rather than configure</b></para>
        /// ADRZERO is SINTRAN's, not ours: it is chosen by the ND-500 monitor's
        /// DEFINE-MEMORY-CONFIGURATION and it moves with the machine's memory size (measured
        /// 2026-08-27: page 2112 on a 2 MB ND-100, page 4096 on a 4 MB one, SAME pack). Nothing in
        /// the ACCP command stream announces it, so the station cannot be told it at attach time
        /// and a hardcoded window base is wrong on any machine that picked a different one.
        ///
        /// <para><b>What makes this a measurement and not a guess</b></para>
        /// VPARP is the one exchange that carries a value we know independently: SINTRAN writes
        /// <see cref="VparpTestPattern"/> at the pointer and compares the echo against it
        /// (S3SM5 052262-052275). So finding that exact 32-bit pattern in the window at address A
        /// means SINTRAN's parameter area is at A, and ADRZERO is A minus the pointer. Two guards
        /// keep a coincidence from being adopted:
        ///  - the derived base must be 2048-byte aligned, because ADRZERO is an ND-100 PAGE number.
        ///  - exactly one candidate must survive; several equally-plausible hits prove nothing and
        ///    are rejected rather than picked between.
        /// </remarks>
        private bool CalibrateNd500Zero(uint pointer)
        {
            if (!_mpm.IsConfigured || _mpm.Size < 4)
                return false;

            ushort hi = (ushort)(VparpTestPattern >> 16);
            ushort lo = unchecked((ushort)VparpTestPattern);

            uint found = 0;
            int hits = 0;
            uint end = _mpm.Start + _mpm.Size - 4;
            for (uint a = _mpm.Start; a < end; a += 2)
            {
                if (_mpm.ReadWord(a) != hi || _mpm.ReadWord(a + 2) != lo)
                    continue;
                if (a < pointer)
                    continue;                       // would put ADRZERO below zero
                uint candidate = a - pointer;
                if ((candidate & 0x7FF) != 0)
                    continue;                       // ADRZERO is a PAGE number: 2048-byte aligned
                if (hits == 0) { found = candidate; hits = 1; }
                else if (candidate != found) { hits++; }
            }

            if (hits != 1)
            {
                AppendAccpDiagnostic(hits == 0
                    ? "ADRZERO calibration: pattern 0x65969B49 not found at any page-aligned offset - "
                      + "leaving the base at the window start."
                    : $"ADRZERO calibration: {hits} different page-aligned candidates - ambiguous, "
                      + "refusing to pick one.");
                return false;
            }

            if (found == Nd500ZeroByte)
                return false;                       // already right; nothing to change

            AppendAccpDiagnostic(
                $"ADRZERO calibration: ND-500 address zero is 0x{found:X8} "
                + $"(ND-100 page {System.Convert.ToString(found / 2048, 8)}B), not the window base "
                + $"0x{_mpm.Start:X8}. Correcting by 0x{found - _mpm.Start:X}.");
            Log($"ADRZERO calibrated to 0x{found:X8} from the VPARP test pattern.");
            _nd500ZeroByte = found;
            return true;
        }

        private void SendVparpEcho(int replyOmd)
        {
            if (Fabric == null)
                return;

            if (!_accpParameterPointerSet)
            {
                LastVparpDebug = "VPARP: no parameter pointer set -> Messnak 1";
                AppendAccpDiagnostic(LastVparpDebug);
                SendAccpMessnak(replyOmd, errorCode: 1); // 1 = no parameter pointer
                return;
            }

            // The LPARP pointer is a plain BYTE offset - no 16-bit-word index, no MAR scaling.
            // Carved from SINTRAN's own arithmetic (S3SM5 052250-052257: the parameter-area base
            // from the CPU descriptor, +16 WORDS, shifted left 6, minus the ADRZERO page cell,
            // shifted right 5 - the net is 2*(base+16) - ADRZERO_page*2048, and the *2 is the
            // word-to-byte conversion). It is relative to ADRZERO, NOT to the window base, which
            // is why this resolves through ResolveNd500Byte.
            //
            // If we are not calibrated yet and the value does not match, CalibrateNd500Zero
            // finds the real ADRZERO from the pattern SINTRAN itself wrote, and we answer from
            // the corrected address - so the first VPARP after a memory reconfiguration still
            // passes instead of failing the whole control-store load.
            uint addr = ResolveNd500Byte(_accpParameterPointer);
            uint echo = ReadMpm32(addr);
            if (echo != VparpTestPattern && CalibrateNd500Zero(_accpParameterPointer))
            {
                addr = ResolveNd500Byte(_accpParameterPointer);
                echo = ReadMpm32(addr);
            }
            uint sz = _mpm.Size > 0 ? _mpm.Size : 1;

            // DIAGNOSTIC (carve §4 OPEN - pointer scaling): the self-consistency check
            // fails when we echo the WRONG cell. ptr=0x800 as a byte offset lands in the
            // CS-staging region (stale microcode data), so the real param cell may be at a
            // different scaling. Read BOTH candidate cells so one run pins which holds the
            // word SINTRAN actually wrote (correlate with the ring access-trace writes):
            //   - byte offset (current):  base + ptr
            //   - 16-bit word index:      base + ptr*2
            uint addrWordScaled = _mpm.Start + ((_accpParameterPointer * 2u) % sz);
            uint echoWordScaled = ReadMpm32(addrWordScaled);
            LastVparpDebug =
                $"VPARP ptr=0x{_accpParameterPointer:X8} " +
                $"byte@0x{addr:X8}=0x{echo:X8} " +
                $"word@0x{addrWordScaled:X8}=0x{echoWordScaled:X8}";

            // RECORD IT NOW, not at a checkpoint. When VPARP does not satisfy SINTRAN the control
            // store never loads and the monitor retries forever, so the harness checkpoint that
            // prints LastVparpDebug is never reached - the failure prevents its own report.
            // Measured 2026-08-27: 25+ minutes at one core pinned, zero output.
            //
            // The echo value is the whole question: a byte read of 0x00000000 here means the cell
            // SINTRAN is supposed to have written is untouched, which points at the pointer
            // semantics or at ordering, NOT at this method.
            AppendAccpDiagnostic(LastVparpDebug);

            // When the echo is zero we do not yet know WHY. Survey the whole window once
            // (a few times at most) so the address SINTRAN actually wrote shows itself
            // instead of us testing one guessed cell after another.
            if (echo != VparpTestPattern && _vparpSurveysLeft > 0)
            {
                _vparpSurveysLeft--;
                AppendAccpDiagnostic("VPARP hunt: " + HuntVparpPattern(addr));
                AppendAccpDiagnostic("VPARP survey: " + SurveyNonZeroWindow());
            }

            // Messack body = [ack byte 0][4-byte test pattern, MS byte first].
            byte[] body =
            {
                0x00,
                (byte)(echo >> 24), (byte)(echo >> 16), (byte)(echo >> 8), (byte)echo,
            };
            RecordAccpExchange(outbound: true, omd: replyOmd, payload: body, note: "VPARP echo");
            NoteAccpReply();
            SendMultibyteMessage(Fabric, _accpMessage.Source, replyOmd, sourceOmd: 3, body);
        }

        /// <summary>
        /// CMWWC (023B / 0x13): DMA one control-store page MPM -> modeled control store.
        ///
        /// The staging block lives at the LPARP pointer (window offset, so absolute
        /// = _mpm.Start + _accpParameterPointer). Layout [V empirical + manual §5.3.18]:
        ///   word0 = N   (microword count for this pulse, observed 128)
        ///   word1 = CS microword address (0, 128, 256, ... +N per pulse)
        ///   +4    = N x 8 halfwords of 128-bit microword data
        /// We copy the N microwords into the modeled store at the CS address. No microcode
        /// is executed - this only enables the read-back checksum round-trip.
        /// </summary>
        private void ServiceControlStoreWrite()
        {
            if (!_accpParameterPointerSet)
                return;
            uint pb = ResolveNd500Byte(_accpParameterPointer);   // the parameter block, at ADRZERO + pointer
            int n = ReadNd100Word(pb);                      // word0 = microword count
            uint csWord = ReadNd100Word(pb + 2);            // word1 = CS microword address
            if (n <= 0)
                return;
            if (_controlStore == null)
                _controlStore = new ushort[ControlStoreHalfwords];
            uint dst = csWord * 8u;                          // 8 halfwords per 128-bit microword
            uint src = pb + 4;                               // data region
            int halfwords = n * 8;
            for (int i = 0; i < halfwords; i++)
            {
                if (dst + (uint)i >= ControlStoreHalfwords)
                    break;
                _controlStore[dst + (uint)i] = ReadNd100Word(src + (uint)(i * 2));
            }

            // Push the completed microwords into the real control store, when one is attached,
            // so what SINTRAN loaded is what a CpuND5000UC would execute. Without this the
            // emulated CS-load only ever fed the read-back checksum - the store the CPU runs
            // from stayed empty, and the round trip still agreed with itself.
            PushLoadedMicrowordsToRealStore(csWord, n);
            // DIAGNOSTIC: what did CMWWC actually read from pb+4? If this is the repeating param
            // fill (0040 0000 0001 8000 ...) rather than CS microwords, the data source/timing is
            // wrong and the read-back checksum can never match.
            if (_cmwwcLogCount < 6 && _accpExchangeLog.Count < ACCP_EXCHANGE_LOG_CAP)
            {
                _cmwwcLogCount++;
                var sb = new System.Text.StringBuilder(120);
                sb.Append("CMWWC N=").Append(n).Append(" csWord=0x").Append(csWord.ToString("X4")).Append(" pb+4=[");
                for (int i = 0; i < 12; i++) { if (i != 0) sb.Append(' '); sb.Append(ReadNd100Word(src + (uint)(i * 2)).ToString("X4")); }
                sb.Append(']');
                _accpExchangeLog.Add(sb.ToString());
                // Also to the diagnostic FILE. The exchange log only comes out through the
                // debugger CLI, and an interactive RetroCore started with a redirected stdin has
                // no CLI - which is exactly the case where the control-store load has to be
                // diagnosed. Without this the first pulses are invisible in the one place a live
                // operator can actually read.
                AppendAccpDiagnostic(sb.ToString());
            }
            else
            {
                // After the first few payload dumps, keep a ONE-LINE-PER-PULSE trail with no
                // payload. The cap on the dumps above exists so the exchange log is not drowned
                // in microcode staging traffic - but with only the capped dumps in the file there
                // is no way to tell "the load stopped after six pulses" from "the LOG stopped
                // after six pulses", and those have completely different causes. The counter is
                // the denominator that makes the trail checkable.
                _cmwwcLogCount++;
                AppendAccpDiagnostic($"CMWWC pulse {_cmwwcLogCount} N={n} csWord=0x{csWord:X4}");
            }
        }
        /// <summary>
        /// Copy microwords the emulated CS-load staged into the real control store.
        /// </summary>
        /// <param name="firstCsWord">
        /// Address of the first microword staged by this pulse.
        /// </param>
        /// <param name="count">
        /// How many microwords the pulse carried.
        /// </param>
        /// <remarks>
        /// No-op when no real store is attached. Each 128-bit microword is reassembled from
        /// its eight halfwords, slice 0 being bits 127-112, which is the order the staging
        /// buffer holds them in and the order the ACCP shifts them.
        /// </remarks>
        private void PushLoadedMicrowordsToRealStore(uint firstCsWord, int count)
        {
            if (_realControlStore == null || _controlStore == null)
            {
                return;
            }

            for (int m = 0; m < count; m++)
            {
                uint csWord = firstCsWord + (uint)m;
                if (csWord >= RetroCore.CPU.Microcode.ND5000UC.ControlStore.WordCount)
                {
                    break;
                }

                uint baseIdx = csWord * 8u;
                if (baseIdx + 7 >= ControlStoreHalfwords)
                {
                    break;
                }

                ulong hi = 0;
                ulong lo = 0;
                for (int i = 0; i < 4; i++)
                {
                    hi = (hi << 16) | _controlStore[baseIdx + (uint)i];
                    lo = (lo << 16) | _controlStore[baseIdx + 4u + (uint)i];
                }

                _realControlStore.WriteWord((int)csWord, hi, lo);
            }
        }

        private int _cmwwcLogCount;

        /// <summary>
        /// CMRWC (025B / 0x15) = DUCS "Dump Control Store Via Memory". The real ACCP dumps N
        /// microwords from the control store into the LPARP parameter field, followed by their
        /// checksum addend; JRWCS (030-S3SM5:045771) then reads that block back and requires
        /// addend == Sigma(microwords) mod 2^16, else EILOCS "Checksum error".
        /// The command carries only {N, CS-address} - the buffer address came out-of-band from
        /// LPARP - so here we arm read-back interception at pb and let TryOverrideMpmRead supply
        /// both the microwords and the trailing addend, making the checksum self-consistent by
        /// construction. See the block comment on the _ducs* fields for the byte-verified layout.
        /// </summary>
        private void ServiceControlStoreReadback()
        {
            if (!_accpParameterPointerSet || _controlStore == null)
                return;
            uint pb = ResolveNd500Byte(_accpParameterPointer);
            int n = ReadNd100Word(pb);          // region-24 param word0 = microword count
            uint csWord = ReadNd100Word(pb + 2); // region-24 param word1 = control-store address
            if (n <= 0)
                return;

            // Arm interception for JRWCS's imminent read-back: N microwords * 8 halfwords, then the
            // addend = their 16-bit wrapping sum (matching JRWCS's plain ADD loop at 046036-046045).
            _ducsActive = true;
            _ducsCsWord = csWord;
            _ducsOverrideCount = 0;
            _ducsCallCount++;
            // THE CHECKSUM MUST COME FROM THE SAME STORE THE READ-BACK WILL SERVE.
            //
            // This loop used to sum _controlStore (the staging buffer) directly while the
            // read-back it is meant to match is supplied by TryOverrideMpmRead -> ReadCsHalfword,
            // which PREFERS _realControlStore when a CPU is attached. Two sources for one
            // quantity - the same "one piece of hardware, two models" defect called out on the
            // _realControlStore field itself.
            //
            // It could not bite on the macro round: with no CPU attached _realControlStore is
            // null, ReadCsHalfword falls back to the staging buffer, and the two agree by
            // accident. Attach the real microword CPU and they can disagree for any word SINTRAN
            // has not written yet - staging reads 0 while the read-back serves whatever the store
            // already holds - so JRWCS's sum fails and SINTRAN prints "Error when loading Control
            // Store". [root-caused 2026-08-30, hw-cpu round vs macro round]
            int cssum = 0;
            for (int i = 0; i < n * 8; i++)
            {
                cssum = (cssum + ReadCsHalfword(csWord + (uint)(i / 8), (uint)(i % 8))) & 0xFFFF;
            }
            if (_ducsCallCount <= 8 && _accpExchangeLog.Count < ACCP_EXCHANGE_LOG_CAP)
                _accpExchangeLog.Add($"DUCS-ARM #{_ducsCallCount} N={n} csWord=0x{csWord:X4} SigmaR25=0x{cssum:X4} cs[0..7]={_controlStore[csWord * 8]:X4},{_controlStore[csWord * 8 + 1]:X4},{_controlStore[csWord * 8 + 2]:X4},{_controlStore[csWord * 8 + 3]:X4},{_controlStore[csWord * 8 + 4]:X4},{_controlStore[csWord * 8 + 5]:X4},{_controlStore[csWord * 8 + 6]:X4},{_controlStore[csWord * 8 + 7]:X4}");
            int words = n * 8;

            // Read-back interception setup. MOVEW ground truth: ABSRE @044641 reads the block from
            // physical word 0x210400 = byte pb = 0x420800, i.e. the LPARP "parameter field" of
            // manual sec 5.3.20 - NOT a runtime-private buffer.
            _ducsR25BaseByte = pb;                 // read-back base = parameter-area base (FIXED)
            _ducsWords = words;                    // N*8 microword halfwords ...
            _ducsAddend = (ushort)cssum;           // ... then the checksum addend as the NEXT word
            // +1 word: the addend directly follows the microwords in the same parameter field, and
            // ABSLD fetches it at base + N*8 (instruction-trace verified 2026-07-19). Serving it here
            // makes the read-back self-consistent regardless of what stale data the param area holds.
            _ducsBlockBytes = (words + 1) * 2;     // N*8 halfwords + 1 addend halfword, in bytes
        }

        /// <summary>
        /// Send an ACCP Messnak (negative ack) to the ND-100 on <paramref name="replyOmd"/>.
        /// Wire body (§5.3.11) = [error code][ASTS low][ASTS high]. Used for CMALI error 7
        /// (microprogram not alive, e.g. after a terminate) and VPARP error 1 (no
        /// parameter pointer).
        /// </summary>
        private void SendAccpMessnak(int replyOmd, byte errorCode, bool shortForm = false)
        {
            // Arm 0x0D's refusal is the one nak the real firmware sends WITHOUT the two status
            // bytes: measured as exactly FF 0D (REAL-ACCP-COMMAND-STATE-MATRIX-2026-09-18).
            if (shortForm && Fabric != null)
            {
                byte[] shortNak = { 0xFF, errorCode };
                RecordAccpExchange(outbound: true, omd: replyOmd, payload: shortNak, note: "Messnak(short) err=" + errorCode);
                NoteAccpReply();
                SendMultibyteMessage(Fabric, _accpMessage.Source, replyOmd, sourceOmd: 3, shortNak);
                return;
            }

            if (Fabric == null)
                return;
            // The reply's discriminator is the status HIGH byte of the first word, read
            // the same way 5OMBREAD reads CSTS: MFACK(0x00) = ack, MFNACK(0xFF = 377B) =
            // nak. A raw error-code high byte (e.g. 0x07) is neither and reads as "no
            // answer", so put MFNACK(0xFF) in the high byte and carry the error code in
            // the low byte: [0xFF (MFNACK)][error code][ASTS].
            byte[] nak = { 0xFF, errorCode, 0x00 };

            // REAL FIRMWARE SHAPE (measured 2026-09-18, AccpNd500MonStartupHandshakeTests): the
            // ND-324716 firmware naks with FOUR bytes - 0xFF, error code, then two status bytes,
            // which read 0x10 0x11 while the microprogram is not running. Off by default.
            if (RealFirmwareReplyShape)
                nak = new byte[] { 0xFF, errorCode, AccpStatusHigh, AccpStatusLow };

            RecordAccpExchange(outbound: true, omd: replyOmd, payload: nak, note: "Messnak err=" + errorCode);
            NoteAccpReply();
            SendMultibyteMessage(Fabric, _accpMessage.Source, replyOmd, sourceOmd: 3, nak);
        }

        /// <summary>
        /// Build the microcode-visible ACCP flag word (microcode operand
        /// A,SPEC,AFLAG, decimal A-source 0151 octal).
        ///
        /// Bit 9 = AOBF ("AOB has data", the ACCP_READ/ACCP_WAITI spin) and bit 10
        /// = AIBF ("AIB still full", the ACCP_WRITE/ACCP_WAITO spin). Both were
        /// originally INFERRED from the wait-loop polarity; the 2026-08-04 sweep of
        /// the real MICRO-5800-B30 control store CONFIRMED them, so that caveat is
        /// gone.
        ///
        /// When a microcode CPU is attached this delegates to its
        /// <see cref="RetroCore.CPU.Microcode.ND5000UC.AccessModule.ReadAflag"/>,
        /// which is the register the microcode actually reads. That composer carries
        /// four more bits this method never could - 5 async trap (also ATRAP), 6
        /// other trap, 11 power-fail, 12 OCB pending - and those are precisely the
        /// bits SCAN_ACCP @0o16554 tests. A flag word that can only ever hold bits 9
        /// and 10 reads as zero for an idle ACCP, which is why OCB_CLNUP always took
        /// its early exit.
        ///
        /// The two-bit form below remains for the detached case (functional and unit
        /// -test paths with no CpuND5000UC), where there is no other register file.
        /// </summary>
        /// <returns>
        /// The microcode-visible AFLAG word.
        /// </returns>
        public ushort MicroReadAFlags()
        {
            if (_access != null)
            {
                return (ushort)_access.ReadAflag();
            }

            ushort flags = 0;
            if (_aobf)
                flags |= 1 << 9;
            if (_aibf)
                flags |= 1 << 10;
            return flags;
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
