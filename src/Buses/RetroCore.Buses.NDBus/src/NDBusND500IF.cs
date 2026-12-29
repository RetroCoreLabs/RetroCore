//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define DEBUG_DETAIL
#define DEBUG_MPM_ACCESS
#define SIMULATED_ND500

using System;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Buses.NDBus.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// PCB 3022
    /// ND-500 INTERFACE
    /// </summary>

    /*
		You may connect a maximum of 5 ND-500 computers to one ND-100.
		Each ND-500 computer requires a ND-500 interface in the ND-100.
		If you for example have 3 ND-500 computers connected to the ND-100, the first interface must have the thumbwheel set to 0,
		the second interface thumbwheel is set to 1 and the third interface thumbwheel is set to 2.

		https://www.ndwiki.org/wiki/3022
		http://www.norsk-data.com/hardware/nd-100/nd-322622.html

	    Training manual
		http://norsk-data.com/library/libsw/ND-NEC-01-EN.pdf

		Connectors
			(A) ND-500 interface
			(B) Not present
			(C) Standard ND-100 system bus

	    3022/5015 Interface Card System:

	    ND-100 Side                   ND-500 Side
		+- 3022 Bus Interface     <-> 5015 Control Board (N-500 Control II)
		+- Multiport Memory (MPM5)<-> Direct Memory Access
		+- SINTRAN Monitor        <-> ND-500 Microcode


		Designer for ND-500: Kaare Loechsen, Hoenefoss


	    Communicates with the N-500 PCB 5015 (N-500 Control II)
	    * http://sintran.com/sintran/hardware/nd-500/nd-322515.html

	    AUTHORITY: register semantics below come from the byte-verified SINTRAN carve:
	      E:\Dev\Ronny\NDInsight\SINTRAN\ND500\ND500-BUS-INTERFACE-REFERENCE.md  (sections 3, 10)
	    Design spec + phased plan for this emulation:
	      ND500-BUS-INTERFACE-DESIGN.md  (this folder)
	    The training-manual PDF is a reference only and MAY HAVE BUGS - where they
	    disagree (especially TAG-OUT) the carve wins.

	    IOX offsets (four-mode decode: unlocked/locked x not-test/test), carve section 3.1:

	    | off | sym         | not-test (unlocked)                         | test-mode re-decode          |
	    |-----|-------------|---------------------------------------------|------------------------------|
	    | 0/1 | RMAR5/LMAR5 | read/load 24-bit MAR (two-step flip-flop)   | same                         |
	    | 2   | RSTA5       | read STATUS (always)                        | read STATUS                  |
	    | 3   | LSTA5       | -                                           | load STATUS (unlocked+test)  |
	    | 4/5 | RCON5/LCON5 | read/load CONTROL                           | same                         |
	    | 6   | MCLR5       | master-clear strobe (restart microcode CS 0)| load DATA                    |
	    | 7   | TERM5       | terminate                                   | load DATA                    |
	    | 10  | RTAG5       | read TAG-IN                                 | load upper-limit             |
	    | 11  | LTAG5       | write TAG-IN code -> lands on the 5015      | load upper-limit             |
	    | 12  | RLOW5       | read DATAX + lower-limit                    | limit loads                  |
	    | 13  | LLOW5(WDAT) | write DATAX + lower-limit                   | limit loads                  |
	    | 14  | SLOC5       | set lock                                    | -                            |
	    | 15  | CLKD5       | clock DATA                                  | -                            |
	    | 16  | UNLC5       | release lock                                | -                            |
	    | 17  | RETG5       | return-gate: bit0 reverse tag bus, bit1 = micro STOP bit | -               |

	    TAG-IN / TAG-OUT - what they REALLY are (carve section 10):

	    The TAG registers are the register-level control channel between the 3022 and the
	    5015, used by the ND-500 microcode, the microcode loader and the test programs.
	    SINTRAN never uses them in normal operation. They are NOT a message protocol and
	    carry NO "monitor call" or "page fault" codes.

	    The Naming Convention (CORRECTED per carve 10.1/10.2 - the previous version of
	    this block had both directions swapped):

	    The names are from the 5015 card's viewpoint (ND-500 side), NOT the 3022's:

	                      3022 Card (in ND-100)
	                      ┌─────────────────────┐
	                      │                     │
	     ND-500 ◄─────────│ TAG-IN              │  "IN" = strobe codes going INTO the
	     (5015)           │ (ND-100 writes via  │         5015: DICLK1/2, DUCLK, WACLK,
	                      │  LTAG5, offset 11)  │         BRKCLK, TGCLK, CNTCLK, ...
	                      │                     │
	                      │ TAG-OUT             │  "OUT" = codes coming OUT of the 5015,
	     ND-500 ─────────►│ (ND-500 microcode   │          driven BY the ND-500 microcode:
	     (5015)           │  drives this)       │          r/w MAR, STATUS, DATA (DMA 6/7)
	                      └─────────────────────┘

	    So to be absolutely clear:
	    ┌──────────┬─────────────────┬────────────────┬───────────────┬──────────────────────────────────────────────┐
	    │ Register │    Direction    │   Written By   │    Read By    │                   Purpose                    │
	    ├──────────┼─────────────────┼────────────────┼───────────────┼──────────────────────────────────────────────┤
	    │ TAG-IN   │ ND-100 → 5015   │ ND-100 (LTAG5) │ 5015 hardware │ 16 strobe codes: clock/enable 5015 registers │
	    │          │                 │                │               │ + the control-store (microcode) load path    │
	    ├──────────┼─────────────────┼────────────────┼───────────────┼──────────────────────────────────────────────┤
	    │ TAG-OUT  │ 5015 → 3022     │ ND-500         │ 3022 hardware │ 8 codes operating the 3022's own registers:  │
	    │          │                 │ microcode      │               │ r/w MAR, STATUS, CONTROL, reset-activate,    │
	    │          │                 │                │               │ r/w DATA + ND-100 memory (DMA, codes 6/7)    │
	    └──────────┴─────────────────┴────────────────┴───────────────┴──────────────────────────────────────────────┘

	    IOX Commands (from ND-100)
	    ┌─────────┬───────────┬─────────────────────────────────────────────────────┐
	    │ Command │  Offset   │                    What It Does                     │
	    ├─────────┼───────────┼─────────────────────────────────────────────────────┤
	    │ RTAG5   │ +8 (010)  │ Read TAG register back (bit 5 = return TAG-IN bits) │
	    ├─────────┼───────────┼─────────────────────────────────────────────────────┤
	    │ LTAG5   │ +9 (011)  │ Write TAG-IN strobe code to the 5015                │
	    └─────────┴───────────┴─────────────────────────────────────────────────────┘

	    Visual Communication Flow

	    ┌─────────────────────────────────────────────────────────────────────────┐
	    │                              ND-500                                     │
	    │                                                                         │
	    │   Microcode drives TAG-OUT (r/w 3022 regs, DMA 6/7) ────┐               │
	    │                                                         │               │
	    │   5015 registers clocked by TAG-IN strobes ◄────────────┼────┐          │
	    │   (DATA-IN/OUT, WA, BREAK, CSCNT)                       │    │          │
	    └─────────────────────────────────────────────────────────┼────┼──────────┘
	                                                              │    │
	                          MPM5 Shared Memory                  │    │
	                          ┌────────────┐                      │    │
	                          │ message    │  MICFU/N5STA/STOPR   │    │
	                          │ block      │  (the REAL protocol) │    │
	                          └────────────┘                      │    │
	                                                              │    │
	                      Interface cable (DBU + TAG lines)       │    │
	                      ════════════════════════════════════════╪════╪═════════
	                                                              │    │
	                                                              ▼    │
	    ┌─────────────────────────────────────────────────────────────────────────┐
	    │                          3022 Interface Card                            │
	    │                          (sits in ND-100)                               │
	    │                                                                         │
	    │   ┌──────────────┐                      ┌──────────────┐                │
	    │   │   TAG-OUT    │◄─────────────────────│  from ND-500 │                │
	    │   │   (arrives)  │   ND-500 microcode   │  microcode   │                │
	    │   └──────────────┘   drives this        └──────────────┘                │
	    │          │                                                              │
	    │          │ operates the 3022's own registers                            │
	    │          ▼ (MAR / STATUS / CONTROL / DATA + ND-100 memory DMA)          │
	    │                                                                         │
	    │   ┌──────────────┐                      ┌──────────────┐                │
	    │   │   TAG-IN     │─────────────────────►│  to 5015     │────────────────┼──►
	    │   │   Register   │   ND-100 writes      │  (strobes)   │                │
	    │   └──────────────┘   this register      └──────────────┘                │
	    │          ▲                                                              │
	    │          │ LTAG5 (IOX +9 / 011)                                         │
	    │          │ ND-100 writes this (RTAG5 +8 reads it back)                  │
	    │                                                                         │
	    └─────────────────────────────────────────────────────────────────────────┘

	    NOTE: SINTRAN does NOT use the TAG channel in normal operation - only the
	    microcode loader and test programs do. Requests, answers and completion travel
	    in the MPM5 message block + STATUS/CONTROL + the level-12 interrupt:

	    Typical MON 60B Communication Sequence (the REAL one, carve sections 5-6)

	    Step 1: ND-100 activates the ND-500
	      1. SINTRAN builds the message block in MPM5 (MICFU command, parameters)
	      2. Loads 3022 MAR with the message address (two writes via LMAR5)
	      3. Writes CONTROL activate (bit 2) via LCON5 -> STATUS: locked+busy, finished clear

	    Step 2: ND-500 fetches and executes
	      ND-500 Microcode:
	        1. Fetches the message from MPM5 / ND-100 memory (TAG-OUT code 6 = DMA read)
	        2. Executes the MICFU command
	        3. Writes the answer status into N5STA + result fields (TAG-OUT code 7 = DMA write)

	    Step 3: Completion
	      3022 sets STATUS finished, clears busy+lock; if CONTROL bit 0 (int-enable)
	      was set, raises LEVEL 12 with the thumbwheel ident.

	    Step 4: ND-100 services the interrupt
	      Level-12 ISR (5STDRIV) reads STATUS, walks the mailbox queue, dispatches on
	      N5STA / STOPR (DECOMESS -> MCHANDLE for monitor calls).

	    Summary Table
	    ┌───────────────────────────────────┬──────────────────┬─────────────────────┬──────────────┐
	    │        What You Want To Do        │   Who Does It    │   Which Mechanism   │ IOX Command  │
	    ├───────────────────────────────────┼──────────────────┼─────────────────────┼──────────────┤
	    │ ND-100 starts an ND-500 operation │ ND-100 writes    │ MPM5 message + MAR  │ LMAR5, LCON5 │
	    │                                   │                  │ + CONTROL activate  │              │
	    ├───────────────────────────────────┼──────────────────┼─────────────────────┼──────────────┤
	    │ ND-500 fetches request / writes   │ ND-500 microcode │ TAG-OUT codes 6/7   │ (hardware)   │
	    │ answer                            │                  │ (DMA on ND-100 mem) │              │
	    ├───────────────────────────────────┼──────────────────┼─────────────────────┼──────────────┤
	    │ ND-500 signals completion         │ 3022 hardware    │ STATUS finished     │ RSTA5 to see │
	    │                                   │                  │ + level-12 int      │              │
	    ├───────────────────────────────────┼──────────────────┼─────────────────────┼──────────────┤
	    │ ND-100 strobes 5015 registers /   │ ND-100 writes    │ TAG-IN codes        │ LTAG5 (+9)   │
	    │ loads control store               │                  │ (WACLK/BRKCLK/...)  │              │
	    └───────────────────────────────────┴──────────────────┴─────────────────────┴──────────────┘

	    - TAG-IN  = what goes IN to the 5015  = FROM ND-100 (register strobes)
	    - TAG-OUT = what comes OUT of the 5015 = FROM the ND-500 microcode

	    - TAG-IN  (ND-100 -> 5015): written by the ND-100 via LTAG5 (offset 11).
	      Bits 0-3 = 16 strobe codes that clock/enable 5015 registers (DICLK1, DICLK2,
	      DUCLK, WACLK, BRKCLK, TGCLK, CNTCLK, DIEN, DUEN, WAR, BRKR, CNTR, RESBRK, DUNL,
	      EOUTEN). Bit 5 (octal 040) returns the TAG-IN bits. See enum TagInCodes.
	      This is also the control-store (microcode) load path: WA + BREAK + CSCNT.

	    - TAG-OUT (5015 -> 3022): driven by the ND-500 MICROCODE. Bits 0-2 = 8 codes
	      operating on the 3022's own registers: read/write MAR, read/write STATUS,
	      read CONTROL, reset-activate, read/write DATA (+ ND-100 memory). Codes 6/7 are
	      how the microcode performs DMA against ND-100 memory - fetching the message
	      block and writing answers. Bit 3 = "ND-100 if 0", bit 7 = MOST half select.
	      See enum TagOutCodes.

	    Monitor calls, page faults and completion do NOT travel in TAG codes. They travel
	    in the 5MPM message block (MICFU/N5STA/STOPR fields); completion raises the
	    level-12 interrupt through the activate/finish protocol (STATUS busy/finished +
	    CONTROL int-enable). A previous version of this file documented a fabricated
	    "high-level TAG code" protocol (8=MonitorCall / 9=PageFault / 16=OperationComplete);
	    it exists in neither the hardware nor SINTRAN and has been removed (carve 10.3).
	 */

    public partial class NDBusND500IF : NDBusDeviceBase, IServicerHost
    {

        // The fabricated "high-level TAG code" protocol (TagInHighLevelCodes 8=MonitorCall /
        // 9=PageFault / 16=OperationComplete, TagOutHighLevelCodes, TagRegisterFormat with a
        // 5-bit code field + process number in bits 8-11) has been DELETED. It exists in
        // neither the hardware nor SINTRAN: the TAG-IN code field is 4 bits (16 is
        // unrepresentable), code 8 is DIEN and code 9 is DUEN. Monitor calls travel in the
        // 5MPM message block, not in TAG codes. Authority: carve section 10.3 of
        // E:\Dev\Ronny\NDInsight\SINTRAN\ND500\ND500-BUS-INTERFACE-REFERENCE.md

        // The 5MPM mailbox protocol vocabulary (N5MessageStatus, N5MicroFunction -
        // formerly nested MicroFunction - and N5MessageOffsets) moved VERBATIM to
        // Emulated.HW\ND\CPU\ND500\Servicer\N5MailboxProtocol.cs in the S0 servicer
        // extraction: the message format belongs to the microcode/SINTRAN protocol,
        // shared by both doorbell generations, not to this bus card.

        // ND500Register enum is now nested inside IND500Cpu interface
        // Use IND500Cpu.ND500Register to access it

        private NDSharedMemory sharedMemory;
        private IND500Cpu nd500Cpu;

        /// <summary>
        /// The shared mailbox servicer (S0 extraction) — the engine formerly inlined
        /// here as ProcessMailboxMessage, now consumed via IServicerHost so the same
        /// engine drives the ND-5000 Octobus station. This 3022 instance defaults to
        /// ND500 generation semantics (§7.3 of the architecture doc); override via
        /// Servicer.Generation (the live oracle runs a 5800 image behind a 3022).
        /// </summary>
        private readonly Nd500MicrocodeServicer servicer;

        // Phase 3: the 5015 CONTROL II card and the interface cable (design doc
        // section 2). Created in the constructor; the CPU attaches to the 5015.
        private ND500ControlII controlII = null!;
        private ND500InterfaceLink link = null!;

        /// <summary>The 5015 CONTROL II card on the other end of the cable.</summary>
        public ND500ControlII ControlII => controlII;

        /// <summary>The interface cable coupling this 3022 to its 5015.</summary>
        public ND500InterfaceLink Link => link;

        /// <summary>Servicer access for tests / generation override / MessageProcessed wiring.</summary>
        public Nd500MicrocodeServicer Servicer => servicer;

        /// <summary>
        /// MPM (Multiport Memory) RAM - dual-ported shared memory between ND-100 and ND-500.
        ///
        /// This is the same physical memory accessible via two ports:
        /// - Port A (ND-100): Physical addresses 0x00420000-0x0043FFFF via DeviceRAM property
        /// - Port B (ND-500): Via bit 31 address convention (0x80000000+ → offset 0+)
        ///
        /// When an ND-500 CPU is attached via AttachCpu(), this RAM is passed to the CPU's
        /// SetMpmMemory() method to enable Port B access.
        /// </summary>
        private RAM _deviceRam;

        // MPM5 access ring buffer. The shared RAM is created as a TracingRam that
        // funnels every ND-100 (SINTRAN, Port A), ND-500 (Port B) and harness-helper
        // byte access into this trace. Disabled by default (zero cost); the harness
        // flips it on (optionally with an address window) to see exactly what SINTRAN
        // reads/writes in the shared memory - e.g. the SWMSG block at byte 0x420E30.
        private readonly MpmAccessTrace _mpmTrace = new MpmAccessTrace(128, "raw-mpm");

        /// <summary>
        /// Circular buffer of the most-recent MPM5 shared-memory byte accesses
        /// (last 128), tagged with the calling thread id so ND-100/SINTRAN traffic
        /// is distinguishable from ND-500 traffic. Enable it (optionally windowed)
        /// before a run, then <c>MpmTrace.Dump()</c> afterwards.
        /// </summary>
        public MpmAccessTrace MpmTrace => _mpmTrace;

        #region Shared Memory Configuration

        /// <summary>
        /// Default shared memory start address in ND-100 physical address space.
        /// MPM5 memory window base address as seen by ND-100.
        /// Address 0x00420000 = physical page 0x420 (page 1056 decimal).
        ///
        /// IMPORTANT: ND-100 uses 16-bit WORD addressing. Every memory access is 16 bits.
        /// There is no byte addressing on ND-100 - the data bus is always 16 bits wide.
        /// </summary>
        public const uint DEFAULT_SHARED_MEMORY_START = 0x00420000;

        /// <summary>
        /// Default shared memory size in bytes (for emulator array allocation).
        /// 8MB shared memory for ND-500 MPM.
        ///
        /// NOTE: This is expressed in bytes for C# array allocation purposes.
        /// ND-100 sees this as 4M words (16-bit word addressing).
        /// ND-500 sees this as 8MB (byte addressing with bit 31 for MPM access).
        /// </summary>
        public const uint DEFAULT_SHARED_MEMORY_SIZE = 8 * 1024 * 1024; // 8MB = 4M words

        /// <summary>
        /// Current shared memory (MPM) start address in ND-100 physical address space.
        /// This is the Port A base address for ND-100 word access.
        /// Default: 0x00420000.
        ///
        /// ND-100 accesses MPM using 16-bit word addresses from this base.
        /// Every read/write is a full 16-bit word - no byte access.
        /// </summary>
        public uint SharedMemoryStart { get; private set; }

        /// <summary>
        /// Current shared memory (MPM) size in bytes (for emulator purposes).
        /// Default: 8MB.
        ///
        /// ND-100 (Port A): Word addresses 0 to (SharedMemorySize/2 - 1), 16-bit access only.
        /// ND-500 (Port B): Byte offsets 0 to (SharedMemorySize - 1) via bit 31 addressing.
        /// </summary>
        public uint SharedMemorySize { get; private set; }

        #endregion

        // Internal state registers
        UInt32 mar;         // Memory Address Register (24-bit)
        bool mar_read_ff;   // MAR read flip flop.
        bool mar_write_ff;  // MAR Write flip flop.

        private StatusRegisterBits statusRegister;       // Status register - MUTATE ONLY via the Set/Clear/WriteStatus helpers below

        /// <summary>
        /// R2 review flag R2-1 (bus session 2026-07-17): statusRegister is
        /// mutated from TWO threads - every IOX strobe (TERM5/SLOC5/UNLC5/
        /// LSTA5/...) on the ND-100 thread, and SetOperationComplete on the
        /// CPU run thread (the M1 async stop completion). Read-modify-writes
        /// from both sides can lose bits (e.g. TERM5's unlock overwritten by
        /// a concurrent finished-set). All mutations therefore go through
        /// these locked helpers; READS stay lock-free (16-bit enum read is
        /// atomic, SINTRAN's RSTA5 polls are never delayed).
        /// </summary>
        private readonly object _statusLock = new object();

        private void SetStatusBits(StatusRegisterBits bits)
        {
            lock (_statusLock) { statusRegister |= bits; }
        }

        private void ClearStatusBits(StatusRegisterBits bits)
        {
            lock (_statusLock) { statusRegister &= ~bits; }
        }

        private void WriteStatus(StatusRegisterBits value)
        {
            lock (_statusLock) { statusRegister = value; }
        }

        /// <summary>Set and clear in ONE atomic step (for strobe sequences that do both).</summary>
        private void UpdateStatusBits(StatusRegisterBits set, StatusRegisterBits clear)
        {
            lock (_statusLock) { statusRegister = (statusRegister & ~clear) | set; }
        }
        private ControlWordBits controlRegister;      // Control register
        private uint dataRegister;           // 32-bit data register (for DATA-IN/OUT)
        private uint ioxRegister;            //32 bit IOX register ??
        private ushort tagInRegister;        // TAG-IN register
        private ushort tagOutRegister;       // TAG-OUT register



        /// <summary>
        /// Create ND-500 interface with default shared memory configuration
        /// </summary>
        /// <param name="thumbwheel">Interface number (0-4)</param>
        /// <param name="maxunits">Maximum number of units</param>
        public NDBusND500IF(byte thumbwheel, byte maxunits = 1)
            : this(thumbwheel, DEFAULT_SHARED_MEMORY_START, DEFAULT_SHARED_MEMORY_SIZE, maxunits)
        {
        }

        /// <summary>
        /// Create ND-500 interface with custom shared memory configuration
        /// </summary>
        /// <param name="thumbwheel">Interface number (0-4)</param>
        /// <param name="sharedMemoryStart">Start address of shared memory in ND-100 physical address space</param>
        /// <param name="sharedMemorySize">Size of shared memory in bytes</param>
        /// <param name="maxunits">Maximum number of units</param>
        public NDBusND500IF(byte thumbwheel, uint sharedMemoryStart, uint sharedMemorySize, byte maxunits = 1)
            : base("ND-500", maxunits)
        {
            switch (thumbwheel)
            {
                case 0:
                    base.NDBusAddressBase = Numeric.ParseIntValue("o60"); // 60-77
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o16");
                    break;

                case 1:

                    base.NDBusAddressBase = Numeric.ParseIntValue("o1060"); // 1060-1077
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o116");
                    break;
                case 2:
                    base.NDBusAddressBase = Numeric.ParseIntValue("o660"); // 660-677
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o36");
                    break;
                case 3:
                    base.NDBusAddressBase = Numeric.ParseIntValue("o760"); // 760-777
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o114");
                    break;
                case 4:
                    base.NDBusAddressBase = Numeric.ParseIntValue("o560"); // 560-577
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o76");
                    break;

            }

            base.SetMemoryName($"ND-500 {Numeric.Num2Str(thumbwheel, trim: true)}");

            base.InterruptLevel = 12; // Connected to interrupt 12
            base.NDBusAddressLength = 16;

            // Initialize shared memory
            SharedMemoryStart = sharedMemoryStart;
            SharedMemorySize = sharedMemorySize;
            InitializeSharedMemory(sharedMemoryStart, sharedMemorySize);

            // Initialize state
            mar = 0;
            mar_read_ff = false;
            mar_write_ff = false;
            WriteStatus(0);
            controlRegister = 0;
            dataRegister = 0;
            tagInRegister = 0;
            tagOutRegister = 0;

            sharedMemory = new NDSharedMemory();

            // S0: the mailbox engine lives in the shared servicer; this card is its
            // ND500-generation host (memory access + completion signalling stay here).
            servicer = new Nd500MicrocodeServicer(this, Nd500Generation.ND500);

            // Phase 3 (design doc section 2): the 5015 CONTROL II card and the
            // interface cable. The 3022 and 5015 talk only through the link;
            // the ND-500 CPU attaches to the 5015 (AttachCpu delegates there).
            controlII = new ND500ControlII();
            link = new ND500InterfaceLink { Nd3022 = this, ControlII = controlII };
            controlII.Link = link;

#if SIMULATED_ND500
            // Use AttachCpu to properly subscribe to TagWritten event
            AttachCpu(new SimulatedND500(sharedMemory));
#endif

        }

        /// <summary>
        /// Attach ND-500 CPU to this bus interface (PCB 3022).
        /// Accepts both real CpuND500 and SimulatedND500 implementations via IND500Cpu interface.
        ///
        /// This method performs two critical setup operations:
        ///
        /// 1. TAG Communication: Subscribes to the CPU's TagWritten event so that when
        ///    the ND-500 writes to its TAG register (e.g., for monitor calls or page faults),
        ///    the interface receives the value and can trigger Level 12 interrupt on ND-100.
        ///
        /// 2. MPM Configuration: Configures the CPU's MPM Port B access by calling
        ///    SetMpmMemory() with the shared DeviceRAM. This enables the ND-500 to access
        ///    the Multiport Memory when bit 31 is set in DATA memory addresses:
        ///    - ND-500 address 0x80000000+ → MPM offset (address &amp; 0x7FFFFFFF)
        ///    - Port A (ND-100): Physical addresses 0x00420000-0x0043FFFF
        ///    - Port B (ND-500): Via bit 31 address convention
        /// </summary>
        /// <param name="cpu">ND-500 CPU implementation (CpuND500 or SimulatedND500)</param>
        public void AttachCpu(IND500Cpu cpu)
        {
            nd500Cpu = cpu;

            // Phase 3: the CPU attaches to the 5015 CONTROL II (design doc
            // section 2) - its TAG writes now travel 5015 -> link -> 3022
            // (OnND500WritesTag) instead of a direct event subscription here.
            controlII.AttachCpu(cpu);

            if (nd500Cpu != null)
            {
                // Configure MPM Port B access for the CPU
                // The ND-500 accesses MPM (Multiport Memory) when bit 31 is set in DATA addresses.
                // This is the same physical memory as DeviceRAM (Port A access by ND-100).
                if (_deviceRam != null)
                {
                    nd500Cpu.SetMpmMemory(_deviceRam, SharedMemorySize);
#if DEBUG_DETAIL
                    Log($"MPM Port B configured for CPU: Size={SharedMemorySize / 1024}KB");
#endif
                }
            }

#if DEBUG_DETAIL
            Log($"ND-500 CPU attached: {cpu?.GetType().Name ?? "null"}");
#endif
        }

        /// <summary>The macro CpuND500 bridge from <see cref="AttachRealCpu"/>, kept so the ND-100
        /// STATUS-register poll (Read -&gt; ReadStatusRegister) can drive the page-in coupling's
        /// poll-based demand-zero fallback while a parked process waits on an unbacked page and the
        /// swapper spins (OnStationPollTick). Null until a real CPU is attached; the call is a no-op
        /// unless the coupling env gates are on and a wait is held.</summary>
        private RetroCore.CPU.ND500.Servicer.Nd500CpuProcessBridge? _realCpuBridge;

        /// <summary>
        /// R2: ONE-CALL production wiring for a REAL CpuND500 behind this 3022.
        /// Wires AttachCpu (TAG-OUT + MPM Port B, one backing array) and the
        /// Nd500CpuProcessBridge (start / MON / restart / trap seams - attaching
        /// it disables the emulated SINTRAN MON layer outright), then optionally
        /// starts the CPU's run thread PARKED (StopMode.WAIT = the idle state;
        /// a taken 3START clears it and wakes the thread).
        ///
        /// ND500 THREADING SHAPE (differs from the octobus station): there is
        /// no doorbell ring - the ACT50 activate runs the servicer SYNCHRONOUSLY
        /// on the ND-100 (IOX) thread, exactly like the live traces (finished
        /// visible in RSTA5 right after the activate for engine-only MICFUs).
        /// Cross-thread safety is the servicer's _engineLock (one microengine)
        /// plus the host's completion thread-identity (validation fix 1a):
        /// stop answers on the CPU thread complete asynchronously.
        /// </summary>
        /// <param name="cpu">The real ND-500 CPU instance.</param>
        /// <param name="startRunThread">false = deterministic single-threaded mode:
        /// no thread, the caller drives RunUntilStop itself (tests).</param>
        /// <returns>The bridge (caller keeps it for Detach on teardown).</returns>
        public RetroCore.CPU.ND500.Servicer.Nd500CpuProcessBridge AttachRealCpu(
            RetroCore.CPU.ND500.CpuND500 cpu, bool startRunThread = true)
        {
            if (cpu == null)
                throw new ArgumentNullException(nameof(cpu));

            AttachCpu(cpu);
            var bridge = new RetroCore.CPU.ND500.Servicer.Nd500CpuProcessBridge(cpu, servicer);

            // The CPU plays the MICROCODE's role for the monitor calls the microcode
            // screens itself, and those differ per generation - so it has to know which
            // machine it is. Copied from the servicer rather than decided here, so there
            // is one authority and the two cannot drift apart.
            cpu.Generation = servicer.Generation;

            cpu.OnRunThreadPark = ServeWaitingActivate;
            if (startRunThread)
            {
                if (cpu.StopMode == RetroCore.CPU.Base.StopMode.NONE)
                    cpu.SetStopMode(RetroCore.CPU.Base.StopMode.WAIT);
                // Thread name keyed by the IOX base = unique per thumbwheel/interface
                cpu.StartRunThread($"ND500-CPU-{NDBusAddressBase:X}");
            }

            _realCpuBridge = bridge;   // kept so ReadStatusRegister can drive the coupling poll fallback
            return bridge;
        }

        /// <summary>
        /// Called by ND-500 CPU when it (the microcode) writes to its TAG register.
        /// Per the carve (section 10.2) this is the TAG-OUT direction: 5015 -> 3022.
        /// The 3-bit code operates on the 3022's own registers; codes 6/7 are the
        /// microcode's DMA against ND-100 memory (message fetch / answer write-back).
        /// </summary>
        /// <param name="tagValue">TAG-OUT value from ND-500 (bits 0-2 code, bit 3 = ND-100 if 0, bit 7 = MOST half)</param>
        public void OnND500WritesTag(ushort tagValue)
        {
            // Latch the microcode-driven TAG-OUT value (RTAG5 reads back the TAG-IN
            // register, not this one - carve 10.1 bit-5 return function)
            tagOutRegister = tagValue;

#if DEBUG_DETAIL
            Log($"ND-500 wrote TAG-OUT: code={(TagOutCodes)(tagValue & 0x07)}, raw=0x{tagValue:X4}");
#endif

            // TAG codes are LOW-LEVEL register strobes, NOT a high-level message protocol.
            // The invented "code 8 = MonitorCall / 9 = PageFault / 16 = OperationComplete" scheme is
            // FABRICATED - it exists in neither the ND hardware nor SINTRAN - and is removed here.
            // Authority: byte-verified carve, section 10 of
            //   E:\Dev\Ronny\NDInsight\SINTRAN\ND500\ND500-BUS-INTERFACE-REFERENCE.md
            // Completion / level-12 interrupt is driven by the REAL activate/finish protocol
            // (ExecuteND500Operation -> ND500Finished -> LatchLevel12Request), not by TAG codes.
            ProcessTagOut(tagValue);
        }


        // R2-8/R2-9 (hardware ruling, Ronny 2026-07-18; Q7 carve: SINTRAN's 5STDRIV DETECTS
        // completion via the level-12 LINE, not by polling a finished bit - so this line MUST
        // be modelled correctly). The level-12 REQUEST is a LATCH, modelled SEPARATELY from
        // ND500Finished: set at completion, cleared ONLY by IDENT / master-clear / reset.
        // The CPU-visible line is:  Level12Output = InterruptPending AND InterruptEnabled.
        // A new activate may clear ND500Finished but must NEVER clear this latch (that was the
        // R2-9 bug: activate's re-check dropped a pending, unacknowledged level-12). Finished
        // stays as status the driver may still read; pending answers "has the CPU IDENTed it".
        // Written from BOTH the IOX thread (activate/LCON5) and the CPU thread (async stop
        // completion via AnswerWritten), so guarded by _statusLock like statusRegister (R2-1).
        private bool _level12InterruptPending;

        /// <summary>
        /// Latch a level-12 request (a completion occurred) and re-evaluate the output line.
        /// The latch persists until IDENT / master-clear / reset - a new activate must NOT
        /// clear it (R2-9). Called at every genuine completion (SetOperationComplete, TERM5).
        /// </summary>
        private void LatchLevel12Request()
        {
            lock (_statusLock) { _level12InterruptPending = true; }
            // Sample N5STA HERE. SINTRAN's CHN5STATUS reads it at 135012 off this doorbell and
            // routes the whole swapper decode on it - ANSWER(3) reaches DECOMESS/SWPDECODER,
            // WAITING falls to 135061 and the message is dropped silently. Nothing sampled at
            // MON 377B time can see that decision. See Nd500MicrocodeServicer.NoteDoorbellN5Sta.
            servicer.NoteDoorbellN5Sta();
            UpdateLevel12Output();
        }

        /// <summary>
        /// Pure line evaluator (formerly CheckTriggerInterrupt): drive the CPU-visible level-12
        /// line = latched request AND interrupt-enable. NEVER modifies the latch. Call on every
        /// interrupt-enable change (LCON5 bit 0) so a held request re-asserts on re-enable and
        /// drops on disable - the hold-until-IDENT semantics.
        /// </summary>
        private void UpdateLevel12Output()
        {
            bool line;
            lock (_statusLock)
            {
                line = _level12InterruptPending
                    && ((statusRegister & StatusRegisterBits.InterruptEnabled) != 0);
            }
#if DEBUG_DETAIL
            if (line)
            {
                Log($"ND500 level 12 asserted (pending request + interrupts enabled)");
            }
#endif
            SetInterruptBit(line);
        }

        /// <summary>
        /// IDENT for level 12 = the ND-100 acknowledging the ND-500 completion interrupt.
        /// Hardware ruling (Ronny 2026-07-18): the real 3022 does NOT leave interrupts armed
        /// after IDENT - it clears BOTH the enable and the line. So we clear ALL THREE: the
        /// pending latch (request acknowledged), the interrupt-enable at its SOURCE (control
        /// bit 0) AND the status mirror (so a re-mirror can't revive it), and the line bit
        /// (base.IDENT). Aligns with the 7 other NDBus controllers (NDBusDeviceBase documents
        /// the enable-clear override) plus the dedicated latch the others don't need.
        /// </summary>
        internal override ushort IDENT(ushort level)
        {
            if (level == InterruptLevel)
            {
                lock (_statusLock)
                {
                    _level12InterruptPending = false;
                    controlRegister &= ~ControlWordBits.EnableInterruptFromND500; // clear at source (bit 0)
                    statusRegister &= ~StatusRegisterBits.InterruptEnabled;        // clear the mirror
                }
            }
            return base.IDENT(level); // clears the InterruptBits line bit + returns IdentCode
        }

        /// <summary>
        /// Test mode flag from Control Register
        /// </summary>
        public bool isTestMode { get { return (controlRegister & ControlWordBits.TestMode) != 0; } }

        /// <summary>
        /// Interface locked flag
        /// </summary>
        public bool isLocked { get { return (statusRegister & StatusRegisterBits.InterfaceLocked) != 0; } }


        /// <summary>
        /// ND-500 busy flag
        /// </summary>
        public bool isBusy { get { return (statusRegister & StatusRegisterBits.ND500Busy) != 0; } }

        /// <summary>
        /// ND-500 finished flag
        /// </summary>
        public bool isFinished { get { return (statusRegister & StatusRegisterBits.ND500Finished) != 0; } }




        /// <summary>
        /// Read ND-500 CPU register (type-safe access)
        /// </summary>
        public uint ReadCpuRegister(IND500Cpu.ND500Register register)
        {
            if (nd500Cpu == null)
                return 0;

            Registers regs = nd500Cpu.CpuRegisters as Registers;
            if (regs == null)
                return 0;

            switch (register)
            {
                // Core registers
                case IND500Cpu.ND500Register.PC:
                case IND500Cpu.ND500Register.P:
                    return regs.PC;
                case IND500Cpu.ND500Register.ST1:
                    return regs.ST.ST1;
                case IND500Cpu.ND500Register.ST2:
                    return regs.ST.ST2;

                // Integer registers
                case IND500Cpu.ND500Register.I1: return regs.I1;
                case IND500Cpu.ND500Register.I2: return regs.I2;
                case IND500Cpu.ND500Register.I3: return regs.I3;
                case IND500Cpu.ND500Register.I4: return regs.I4;

                // Float accumulators
                case IND500Cpu.ND500Register.A1: return regs.A1;
                case IND500Cpu.ND500Register.A2: return regs.A2;
                case IND500Cpu.ND500Register.A3: return regs.A3;
                case IND500Cpu.ND500Register.A4: return regs.A4;

                // Float extensions
                case IND500Cpu.ND500Register.E1: return regs.E1;
                case IND500Cpu.ND500Register.E2: return regs.E2;
                case IND500Cpu.ND500Register.E3: return regs.E3;
                case IND500Cpu.ND500Register.E4: return regs.E4;

                // Addressing registers
                case IND500Cpu.ND500Register.L: return regs.L;
                case IND500Cpu.ND500Register.B: return regs.B;
                case IND500Cpu.ND500Register.R: return regs.R;

                // Special purpose registers
                case IND500Cpu.ND500Register.TOS: return regs.TOS;
                case IND500Cpu.ND500Register.LL: return regs.LL;
                case IND500Cpu.ND500Register.HL: return regs.HL;
                case IND500Cpu.ND500Register.THA: return regs.THA;

                // Memory management registers
                case IND500Cpu.ND500Register.CED: return regs.CED;
                case IND500Cpu.ND500Register.CAD: return regs.CAD;
                case IND500Cpu.ND500Register.PS: return regs.PS;
                case IND500Cpu.ND500Register.DITBASE: return regs.DITBASE;

                // Control registers
                case IND500Cpu.ND500Register.OTE1: return regs.OTE1;
                case IND500Cpu.ND500Register.OTE2: return regs.OTE2;
                case IND500Cpu.ND500Register.CTE1: return regs.CTE1;
                case IND500Cpu.ND500Register.CTE2: return regs.CTE2;
                case IND500Cpu.ND500Register.MTE1: return regs.MTE1;
                case IND500Cpu.ND500Register.MTE2: return regs.MTE2;
                case IND500Cpu.ND500Register.TEMM1: return regs.TEMM1;
                case IND500Cpu.ND500Register.TEMM2: return regs.TEMM2;

                default:
                    return 0;
            }
        }

        /// <summary>
        /// Write ND-500 CPU register (type-safe access)
        /// </summary>
        public void WriteCpuRegister(IND500Cpu.ND500Register register, uint value)
        {
            if (nd500Cpu == null)
                return;

            Registers regs = nd500Cpu.CpuRegisters as Registers;
            if (regs == null)
                return;

            switch (register)
            {
                // Core registers
                case IND500Cpu.ND500Register.PC:
                case IND500Cpu.ND500Register.P:
                    regs.PC = value;
                    break;
                case IND500Cpu.ND500Register.ST1:
                    regs.ST.ST1 = value;
                    break;
                case IND500Cpu.ND500Register.ST2:
                    regs.ST.ST2 = value;
                    break;

                // Integer registers
                case IND500Cpu.ND500Register.I1: regs.I1 = value; break;
                case IND500Cpu.ND500Register.I2: regs.I2 = value; break;
                case IND500Cpu.ND500Register.I3: regs.I3 = value; break;
                case IND500Cpu.ND500Register.I4: regs.I4 = value; break;

                // Float accumulators
                case IND500Cpu.ND500Register.A1: regs.A1 = value; break;
                case IND500Cpu.ND500Register.A2: regs.A2 = value; break;
                case IND500Cpu.ND500Register.A3: regs.A3 = value; break;
                case IND500Cpu.ND500Register.A4: regs.A4 = value; break;

                // Float extensions
                case IND500Cpu.ND500Register.E1: regs.E1 = value; break;
                case IND500Cpu.ND500Register.E2: regs.E2 = value; break;
                case IND500Cpu.ND500Register.E3: regs.E3 = value; break;
                case IND500Cpu.ND500Register.E4: regs.E4 = value; break;

                // Addressing registers
                case IND500Cpu.ND500Register.L: regs.L = value; break;
                case IND500Cpu.ND500Register.B: regs.B = value; break;
                case IND500Cpu.ND500Register.R: regs.R = value; break;

                // Special purpose registers
                case IND500Cpu.ND500Register.TOS: regs.TOS = value; break;
                case IND500Cpu.ND500Register.LL: regs.LL = value; break;
                case IND500Cpu.ND500Register.HL: regs.HL = value; break;
                case IND500Cpu.ND500Register.THA: regs.THA = value; break;

                // Memory management registers
                case IND500Cpu.ND500Register.CED: regs.CED = value; break;
                case IND500Cpu.ND500Register.CAD: regs.CAD = value; break;
                case IND500Cpu.ND500Register.PS: regs.PS = value; break;
                case IND500Cpu.ND500Register.DITBASE: regs.DITBASE = value; break;

                // Control registers
                case IND500Cpu.ND500Register.OTE1: regs.OTE1 = value; break;
                case IND500Cpu.ND500Register.OTE2: regs.OTE2 = value; break;
                case IND500Cpu.ND500Register.CTE1: regs.CTE1 = value; break;
                case IND500Cpu.ND500Register.CTE2: regs.CTE2 = value; break;
                case IND500Cpu.ND500Register.MTE1: regs.MTE1 = value; break;
                case IND500Cpu.ND500Register.MTE2: regs.MTE2 = value; break;
                case IND500Cpu.ND500Register.TEMM1: regs.TEMM1 = value; break;
                case IND500Cpu.ND500Register.TEMM2: regs.TEMM2 = value; break;
            }
        }

        /// <summary>
        /// Read one 16-bit ND-100 word for the mailbox engine. The address is the
        /// emulator byte address the 24-bit MAR points at (2 bytes per ND-100 word,
        /// matching ReadND100Memory's convention). Addresses inside the shared-memory
        /// window are served from the MPM RAM directly (big-endian) so unit tests can
        /// place the mailbox there without a full ND-100 bus; anything else goes
        /// through the DMA path like the real microcode's TAG-OUT code 6.
        /// </summary>
        private ushort ReadNd100Word(uint byteAddress)
        {
            if (_deviceRam != null &&
                byteAddress >= SharedMemoryStart &&
                byteAddress + 1 < SharedMemoryStart + SharedMemorySize)
            {
                byte hi = _deviceRam.Read(byteAddress);
                byte lo = _deviceRam.Read(byteAddress + 1);
                return (ushort)((hi << 8) | lo);
            }

            // UNIT CHANGE - do not remove. NDBusDeviceBase.DMARead takes a PHYSICAL WORD
            // address and does its own `coreAddress << 1` to reach the byte-addressed
            // ISystemBus.ReadMemory16. This method's parameter is a BYTE address, so it
            // must be halved here. Passing the byte address straight through doubled every
            // address that missed the shared-memory window above. The mailbox never showed
            // it because the mailbox lives INSIDE the window and takes the _deviceRam
            // shortcut, never reaching this line; the bulk block copies (MICFU 30B/31B)
            // take their ND-100 com-buffer address out of the message and land in ordinary
            // ND-100 core, which is exactly the case that came here. Settled 2026-08-20 as
            // research item R4 - and it is ONE bug, not two cancelling: SharedMemoryStart
            // (0x00420000) is a correct BYTE base, confirmed against the live
            // MEMORY-CONFIGURATION reading (ND-500 address 0 = ND-100 word 010200000 =
            // byte 0x420000 = page 004100 * 2048).
            //
            // MEASURED, and it matters for how much you should trust this: the gate-5
            // cpu-stat boot produces BYTE-IDENTICAL console output with and without the
            // `>> 1` (same fatal, same MAR 00010220230, same N500 STATUS 000200, runs
            // 2026-08-20 21:23 and 21:28). So this line is fixed on CONTRACT grounds and
            // is currently UNEXERCISED by that boot - every access it makes stays inside
            // the shared-memory window and returns above. The fix is a precondition for
            // the bulk block copies, not a cure for the cpu-stat stop.
            int word = DMARead(byteAddress >> 1);
            return word < 0 ? (ushort)0 : (ushort)word;
        }

        /// <summary>
        /// Write one 16-bit ND-100 word for the mailbox engine (answer write-back,
        /// the microcode's TAG-OUT code 7 path). Same addressing as ReadNd100Word.
        /// </summary>
        private void WriteNd100Word(uint byteAddress, ushort value)
        {
            if (_deviceRam != null &&
                byteAddress >= SharedMemoryStart &&
                byteAddress + 1 < SharedMemoryStart + SharedMemorySize)
            {
                // Marked so the trace names the SERVICER as the writer. This path pokes the
                // device RAM straight - no CPU store, no DMAWrite - so before this marker its
                // writes showed as `unattributed` on the servicer's own thread while the
                // ND-100's PC stamp made them look like ND-100 code.
                ServicerWriteDepth++;
                try
                {
                    _deviceRam.Write(byteAddress, (byte)(value >> 8));
                    _deviceRam.Write(byteAddress + 1, (byte)(value & 0xFF));
                }
                finally { ServicerWriteDepth--; }
                return;
            }

            // Same unit change as ReadNd100Word - DMAWrite takes a PHYSICAL WORD address
            // and shifts it left itself. See the long note there (research item R4).
            DMAWrite(byteAddress >> 1, value);
        }

        /// <summary>
        /// Read 32-bit value from ND-100 memory (DMA access)
        /// </summary>
        private uint ReadND100Memory(uint address)
        {
            // UNIT INCONSISTENCY, FLAGGED NOT FIXED (2026-08-20, research item R4).
            // DMARead takes a PHYSICAL WORD address, so the `+ 2` below steps TWO words
            // (four bytes) to reach what should be the adjacent 16-bit half. Either this
            // stride is wrong, or `address` is meant as a byte address and the first
            // DMARead is double-shifted - exactly one of the two lines is wrong and I
            // have not established which, so nothing is changed here. This is NOT the
            // path the microword engine uses (CpuND500UCAdapter calls
            // MicrowordDmaReadWord directly); it serves the older TAG 6/7 handler in
            // ProcessTagOut, where the caller passes the raw MAR. Settle it before
            // relying on the TAG 6/7 path for anything.
            int lowWord = DMARead(address);
            int highWord = DMARead(address + 2);

            if (lowWord < 0 || highWord < 0)
                return 0; // Memory access failed

            return ((uint)highWord << 16) | (uint)lowWord;
        }

        /// <summary>
        /// Write 32-bit value to ND-100 memory (DMA access)
        /// </summary>
        private void WriteND100Memory(uint address, uint data)
        {
            // Use DMA mechanism from base class
            DMAWrite(address, (ushort)(data & 0xFFFF));          // Low word
            DMAWrite(address + 2, (ushort)((data >> 16) & 0xFFFF)); // High word
        }

        /// <summary>
        /// Set operation completed and trigger interrupt if enabled
        /// </summary>
        private void SetOperationComplete()
        {
            // One atomic step: no observable busy-cleared-but-not-finished state
            // (this runs on the CPU thread for M1 async stop completions - R2-1)
            UpdateStatusBits(set: StatusRegisterBits.ND500Finished, clear: StatusRegisterBits.ND500Busy);

            // The completion LATCHES the level-12 request (R2-8/R2-9); the line then asserts
            // iff interrupts are enabled. The answer/N5STA write already happened before this
            // call (Q7: no ND-100 poll window -> answer-before-interrupt-edge is the invariant,
            // and it holds - the servicer writes N5STA, then AnswerWritten -> here raises it).
            LatchLevel12Request();
        }

        public override void Reset()
        {
            mar = 0;
            mar_read_ff = false;
            mar_write_ff = false;
            // STATUS = 0 leaves bit 9 (5CLOST, micro clock stopped) CLEAR = control
            // store loaded / clock running. This is the gate the SINTRAN monitor tests
            // before VERSION etc. - it must pass on a ready/idle ND-500 (design doc
            // section 5.3, "control-store gate"). Only RETG5 MicroclockStop sets it.
            WriteStatus(0);
            controlRegister = 0;
            dataRegister = 0;
            tagInRegister = 0;
            tagOutRegister = 0;
            ForgetWaitingActivate();

            // Master-clear / reset acknowledges any pending level-12 request (R2-8/R2-9).
            // Both MCLR5 strobe paths (IOX read + write) route through Reset(), so this is
            // the single latch-clear point besides IDENT.
            lock (_statusLock) { _level12InterruptPending = false; }

            // MSTR.CLR discrete travels the cable too (drops a stale 5015 DATA-OUT
            // enable; the 5015 registers and control store survive, as the CS-load
            // protocol requires). Null-guarded: base reset may run before the ctor
            // creates the link.
            link?.MasterClear();

#if DEBUG_DETAIL
            Log($"RESET");
#endif
        }

        /// <summary>
        /// The MICFU code of the last mailbox message processed by the activate/answer
        /// engine, or null if no message has been processed. Diagnostic/test hook.
        /// (Forwards to the shared servicer since the S0 extraction.)
        /// </summary>
        public N5MicroFunction? LastProcessedMicroFunction => servicer.LastProcessedMicroFunction;

        /// <summary>
        /// OPT-IN register-level trace hook (Bug B investigation, 2026-07-18). Null by
        /// default = zero overhead. When set, the 3022 emits one line at each state-
        /// changing event (IOX writes, RETG5 micro-clock stop/restart, activate, and the
        /// mailbox dispatch outcome) so a harness can capture the exact IOX sequence that
        /// underlies the "status" activate/finished oscillation. Reads are NOT traced
        /// (RSTA5 polling would flood). Diagnostic only - carries no protocol semantics.
        /// </summary>
        public Action<string> RegisterTrace;

        /// <summary>
        /// Optional hooks the machine wires to the RTC's <c>PauseWallClock</c>/
        /// <c>ResumeWallClock</c> so the synchronous ND-500 microword engine run in
        /// <see cref="ExecuteND500Operation"/> does not leak host wall-clock time into
        /// SINTRAN's real-time clock (and its ND-500 timeout). Null = no-op (e.g. the
        /// servicer path or deterministic-mode machines).
        /// </summary>
        public Action PauseHostClock;
        public Action ResumeHostClock;

        /// <summary>Emit a register-level trace line if the hook is attached (no-op otherwise).</summary>
        private void Trace3022(string msg) => RegisterTrace?.Invoke(msg);

        /// <summary>
        /// Byte address of the last mailbox message processed. Diagnostic/test hook.
        /// (Forwards to the shared servicer since the S0 extraction.)
        /// </summary>
        public uint LastProcessedMessageAddress => servicer.LastProcessedMessageAddress;

        /// <summary>
        /// Raised when the activate/answer engine has processed a mailbox message —
        /// BEFORE the answer status is written (S0 review F4: result data must be in
        /// place before N5STA:=3 releases SINTRAN; completion is signalled after).
        /// Allows an attached ND-500 CPU / 5015 model to add result data.
        /// (Forwards to the shared servicer since the S0 extraction.)
        /// </summary>
        public event Action<uint, ushort> MessageProcessed
        {
            add => servicer.MessageProcessed += value;
            remove => servicer.MessageProcessed -= value;
        }

        /// <summary>
        /// Command register flag has been set to ActivateND500Operation
        /// </summary>
        private void ExecuteND500Operation()
        {
            // Milestone 4: a microword engine replaces the servicer path outright.
            // The REAL microcode does everything the code below emulates - busy
            // OR'd in before reset-activate, the message fetch/answer DMA, the
            // queue-empty 177777 marker, busy-clear + finished-set - through
            // TAG-OUT strobes against the seams above; completion/level-12 rides
            // the finished edge in MicrowordWriteStatus. Nothing else here may
            // run, or the two engines would double-drive STATUS.
            if (microwordAdapter != null)
            {
                // The engine runs SYNCHRONOUSLY on the ND-100 thread here, so the
                // real host time of a whole macro program lands as a single blocked
                // interval on the ND-100. In wall-clock RTC mode that interval would
                // leak into SINTRAN's real-time clock and burn its ND-500 timeout
                // budget (LINKER-B01 / CAT-CAT5 "ND-500 timeout", 2026-09-06). Freeze
                // the host clock around the run - on real hardware the ND-500 runs
                // concurrently and does not advance the ND-100 RTC for its own account.
                PauseHostClock?.Invoke();
                try
                {
                    microwordAdapter.OnActivate();
                }
                catch (Exception ex)
                {
                    // Same rule as MicrowordMicroStart: an engine decode gap
                    // must never propagate into the ND-100 run loop (measured:
                    // it froze the whole SINTRAN boot as "Unexpected ND100 CPU
                    // exception"). Trace and leave the engine parked.
                    Trace3022($"  MICROWORD ACTIVATE THREW: {ex.GetType().Name}: {ex.Message} " +
                              $"(engine parked at Mpc={Convert.ToString(microwordAdapter.Cpu.State.Mpc, 8)}B)");
                }
                finally
                {
                    ResumeHostClock?.Invoke();
                }
                return;
            }

            // NOTE: the former "operation field 0 = start CPU (clear 5CLOST)" here was
            // FABRICATED and trace-disproven 2026-07-16: SINTRAN's WRTAG helper writes
            // LCON5:=44B around EVERY TAG strobe, and clearing 5CLOST on that write
            // silently restarted the "stopped" micro clock and planted FINISHED,
            // hanging STATUS at the illegal $28. Only RETG5 (stop bit clear) and the
            // MCLR5 master-clear strobe restart the micro clock.

            // An activate while a program runs interrupts the program: see NDBusND500IF.Activate.cs.
            if (InterruptRunningProgram())
            {
                return;
            }

            // The activate/answer engine: on activate the microcode leaves IDLE and
            // DMA-fetches the message the 24-bit MAR points at (carve 5MPM doc).
            bool processed = ProcessMailboxMessage();

            // Completion (finished + level 12) ONLY when a message was actually
            // executed - a bare CONTROL activate (e.g. the WRTAG strobe wrapper)
            // must leave STATUS untouched apart from the lock.
            if (processed)
            {
                SetOperationComplete();
            }

            // Carve-conformant BUSY (CONT-STORE-10611, carved 2026-08-11): the real
            // activate handler ORs STATUS bit 2 in at CS 007572 (TAG 2 read / OR
            // BM#2 / TAG 3 write) BEFORE reset-activate, and a TAKEN start (3START
            // 23B -> 010201 -> ... -> JMPMAP at 011401) leaves the mailbox loop
            // WITHOUT ever reaching the queue-empty busy-clear (011421-011425).
            // So while a started process runs, the real 3022 STATUS shows BUSY;
            // the stop's answer (MSG_END -> AnswerWritten -> SetOperationComplete)
            // clears it, matching the microcode's answer -> queue-empty exit.
            // Busy is deliberately NOT set for bare activates: SINTRAN's WRTAG
            // wraps every TAG strobe in LCON5:=44B with the micro clock STOPPED
            // (live trace 2026-07-16: setting busy per-activate stuck idle RSTA5
            // polls at $204). A synchronously answered message needs no set here
            // either - set-then-cleared inside one IOX has no ND-100 poll window.
            // The processor began to run a process while the queue was read here, so the walk
            // ended before the message: it is served as an activate of a running program.
            if (!processed && MessageStillWaits() && InterruptRunningProgram())
            {
                return;
            }

            if (servicer.ActiveProcessMessageAddress != 0)
            {
                SetStatusBits(StatusRegisterBits.ND500Busy);
            }
        }

        /// <summary>
        /// The activate/answer engine — since the S0 extraction the engine itself is
        /// the shared Nd500MicrocodeServicer (Emulated.HW\ND\CPU\ND500\Servicer);
        /// this method keeps ONLY the 3022-specific doorbell decode: the message
        /// address arrives in the 24-bit MAR (ACT50: two LMAR5 writes, MS first).
        /// Completion (STATUS finished + level 12) stays with the caller
        /// (ExecuteND500Operation) exactly as before.
        /// </summary>
        private bool ProcessMailboxMessage()
        {
            if (mar == 0)
            {
                Trace3022("  PROCMSG skip: mar==0 (bare activate, no completion)");
                return false; // no message pointer - bare activate, no completion
            }

            // MAR is an ND-100 WORD address (live-proven 2026-07-16: the timeout status
            // block showed MAR 010220230B = word 0x212098 = byte 0x424130, inside the
            // MPM window above page 4100B). The engine's memory helpers take emulator
            // BYTE addresses - convert here.
            // S1: the microcode walks the whole message CHAIN from the activation
            // address (MSG_NEXTL, link word at offset 0, -1 sentinel) - so does the
            // servicer. Single-message activations behave exactly as before (every
            // live trace so far has LINK = -1 on the first message).
            uint msgBase = (mar & 0xFFFFFF) << 1;
            System.Threading.Volatile.Write(ref _syncMailboxThreadId, System.Environment.CurrentManagedThreadId);
            try
            {
                // Header the servicer will inspect, read BEFORE ProcessChain mutates N5STA.
                // N5STA word offset 2 (byte +4); MICFU word offset 6 (byte +12); link at +0/+2.
                ushort hdrN5sta = ReadNd100Word(msgBase + 4);
                ushort hdrMicfu = ReadNd100Word(msgBase + 12);
                uint hdrLink = ((uint)ReadNd100Word(msgBase) << 16) | ReadNd100Word(msgBase + 2);
                Trace3022($"  MSGHDR base=0x{msgBase:X6} link=0x{hdrLink:X8} N5STA=0x{hdrN5sta:X4} MICFU=0x{hdrMicfu:X4}");

                // Full message BODY, not just the header. Without this a message whose payload we
                // do not yet decode is invisible in the trace - it shows up as a MICFU name and
                // nothing else, which is exactly how the three 17B DEPOSIT-REGISTER messages
                // SINTRAN sends just before the 21B/23B swapper start went unexamined.
                // 32 words covers the header plus the parameter area of every message shape in
                // the catalog. Only emitted when tracing is on, so it costs nothing in normal runs.
                if (RegisterTrace != null)
                {
                    var msgDump = new System.Text.StringBuilder("    MSGBODY");
                    for (uint w = 0; w < 32; w++)
                    {
                        if ((w & 7) == 0)
                        {
                            msgDump.Append($" |{w:D2}:");
                        }
                        msgDump.Append($" {ReadNd100Word(msgBase + w * 2):X4}");
                    }
                    Trace3022(msgDump.ToString());
                }

                bool processed = servicer.ProcessChain(msgBase);
                Trace3022($"  PROCMSG base=0x{msgBase:X6} -> processed={(processed ? 1 : 0)} lastMICFU={servicer.LastProcessedMicroFunction?.ToString() ?? "-"}");
                return processed;
            }
            finally
            {
                System.Threading.Volatile.Write(ref _syncMailboxThreadId, 0);
            }
        }

    }
}
