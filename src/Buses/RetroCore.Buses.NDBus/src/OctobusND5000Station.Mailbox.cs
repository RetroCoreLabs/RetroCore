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
    // The mailbox layer: the messages for this CPU in the shared memory, and the queue they stand in.
    public partial class OctobusND5000Station
    {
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
    }
}
