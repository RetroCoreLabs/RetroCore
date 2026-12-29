//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500.Servicer
{
    /// <summary>
    /// The bus-side seam of the shared ND-500 mailbox servicer
    /// (ND500-MICROCODE-INTEGRATION-ARCHITECTURE-2026-07-16.md §3.1).
    ///
    /// Implemented by whichever object owns the physical path to ND-100 memory:
    ///  - ND500:  NDBusND500IF (PCB 3022) — MPM window direct + DMA fallback,
    ///    exactly the microcode's TAG-OUT code 6/7 DMA
    ///  - ND-5000:  OctobusND5000Station — MPM-5 shared memory (octobus carries
    ///    no data; ND-05.020.01 ch. 5.3)
    ///
    /// THREADING CONTRACT (architecture §3.2): every method on this interface is
    /// called from the SERVICER's thread — which is the ND-500 CPU's thread when
    /// the CPU runs threaded, or the caller's thread in inline/test mode. An
    /// implementation must therefore be safe to call from a thread that is NOT
    /// the ND-100 emulation thread; in particular AnswerWritten must enqueue any
    /// ND-100 interrupt work rather than calling thread-affine device code.
    /// </summary>
    public interface IServicerHost
    {
        /// <summary>
        /// Write X5PRO, word 6 of this CPU's mailbox extension block: the process number while
        /// the CPU executes a process, -1 (any negative value here) when it does not.
        /// <para>The microprogram writes it in PRNOWR (MICRO-5800-B30 025416): the receiver
        /// process number at message fetch (015207), -1 before IDLE (017433, 017446, 017467).
        /// SINTRAN reads it every 20 ms to add CPU time to that process (MP-P2-N500.NPL 500H2)
        /// and in ACT50 to choose between ringing the doorbell and sending kick 1.</para>
        /// A host with no extension block does nothing.
        /// </summary>
        void WriteCurrentProcess(int processNumber) { }

        /// <summary>
        /// This CPU's number as the microprogram knows it (control store cell 025B,
        /// SAMSON_CPU: 1 for station 070B, 2 for 071B ...), or 0 when the host has none.
        /// It is what a queued message's 5CPUN is compared with before the message is taken.
        /// </summary>
        int MailboxCpuNumber => 0;

        /// <summary>
        /// Ask for one walk of the message queue on the CPU's own thread at its next park
        /// poll, as a kick would. Used after messages that had to wait for a busy CPU have been
        /// put back in the queue. A host with no queue does nothing.
        /// </summary>
        void RequestQueueWalk() { }

        /// <summary>
        /// Read one 16-bit ND-100 word. The address is the emulator BYTE address
        /// (2 bytes per ND-100 word — the 3022 converts its 24-bit word-address
        /// MAR with &lt;&lt;1 before calling the servicer).
        /// </summary>
        ushort ReadNd100Word(uint byteAddress);

        /// <summary>
        /// Write one 16-bit ND-100 word (answer write-back — the microcode's
        /// TAG-OUT code 7 path on ND500). Same addressing as ReadNd100Word.
        /// </summary>
        void WriteNd100Word(uint byteAddress, ushort value);

        /// <summary>
        /// Emulator byte address corresponding to ND-500 address 0. Used by the
        /// 13B/14B RESIRD/RESIWR block copies: "ND-500 address 0 = the MPM window
        /// start" (MEM-CONF: ND-100 page 4100B on the live machine). On the 3022
        /// this is SharedMemoryStart; on the octobus station it is the 5MBBANK
        /// mapping base.
        /// </summary>
        uint Nd500AddressBase { get; }

        /// <summary>
        /// Convert an ex-queue chain address (X5BEX / the per-message LINK word) into the emulator
        /// BYTE address of that message block. TRANSPORT-SPECIFIC (generation seam): the ND500 3022
        /// stores a 24-bit ND-100 WORD address (like MAR) → byte = (link &amp; 0xFFFFFF) &lt;&lt; 1; the
        /// octobus/5MPM stores a WINDOW-RELATIVE ND-500 D-space BYTE offset → byte = Nd500AddressBase +
        /// (link &amp; 0xFFFFFF). Verified octobus 2026-07-21: X5BEX=0xBE30 resolves to a real queue node
        /// at mpmStart+0xBE30=0x42BE30, whereas the ND500 &lt;&lt;1 lands at 0x17C60 outside the window.
        /// DEFAULT = the ND500 3022/MAR convention, so ND500 hosts (and test fakes) need no override;
        /// the octobus station overrides with Nd500AddressBase + byte-offset.
        /// </summary>
        uint ResolveMailboxLink(uint linkValue) => (linkValue & 0xFFFFFF) << 1;

        /// <summary>
        /// INVERSE of ResolveMailboxLink: convert an emulator BYTE address of a message block back into
        /// the pointer VALUE stored in the mailbox (X5FIF answer-ring slot). 3022/MAR = byte&gt;&gt;1
        /// (ND-100 word address); octobus = byte - Nd500AddressBase (window-relative ND-500 D-space byte).
        /// DEFAULT = the ND500 convention; the octobus station overrides.
        /// </summary>
        uint ToMailboxLink(uint messageByteAddress) => messageByteAddress >> 1;

        /// <summary>
        /// A process has stopped and its message is about to be answered. The microprogram has now read the
        /// link of that message again and goes on with the message it names (ND-500 control store
        /// CONT-STORE-10611, 010537-010543 and 011405-011413).
        /// </summary>
        /// <param name="linkValue">
        /// The link word of the message, -1 for the end of the queue.
        /// </param>
        void ProcessStopped(uint linkValue) { }

        /// <summary>
        /// The servicer has written the answer status (N5STA=3/4) into the message.
        /// ND500 3022: no-op — completion (STATUS finished + level 12) is driven
        /// by the activate/finish protocol in ExecuteND500Operation from the
        /// ProcessMessage return value. Octobus (O1): this is where the station
        /// performs the GIVEINT tail — X5FIF ring insert under X5SEM is done by
        /// the servicer itself; the station sends the interrupt frame to the
        /// ND-100 (100401B-shaped word derived from the captured 5OMDNO).
        /// </summary>
        void AnswerWritten(uint messageByteAddress);

        /// <summary>Diagnostic log line from the servicer (debug builds).</summary>
        void ServicerLog(string message);

        /// <summary>
        /// DIAGNOSTIC [Ronny 2026-09-12]: arm/disarm a full shared-memory (MPM) read+write trace for
        /// the duration of a forwarded MON call, so we can see EVERY read and write SINTRAN's handler
        /// makes to shared memory between "MON call forwarded" and "answer returns". Used to
        /// understand the 412B connect, which never writes seg9's growable index. Default no-op;
        /// NDBusND500IF (the 3022 host that owns the MPM trace) implements it.
        /// </summary>
        void SetMonWindowMpmTrace(bool on) { }

        // ── ND-5000 shared-structure seam (octobus contract review 2026-07-17,
        //    flags (a)/(b); designed now so O1 doesn't bolt it on) ──

        /// <summary>
        /// Atomically take the test-and-set semaphore word at the given emulator
        /// byte address (X5SEM = global mailbox header word 0 [NPL-V]): returns
        /// true when the word was free (0) and is now marked taken; false when
        /// already taken. MUST be atomic against BOTH the emulated ND-100's own
        /// test-and-set (SINTRAN SLOCK) and other host threads — i.e. implemented
        /// against the host's backing array (Interlocked), NOT as read-check-write
        /// through ReadNd100Word/WriteNd100Word (octobus review flag (a): that
        /// races the ND-100 thread). The taken-value convention is host-internal;
        /// the ND500 3022 host never contends (no X5SEM in the ND500 driver)
        /// and may implement plainly.
        /// </summary>
        bool TryTakeSemaphore(uint byteAddress);

        /// <summary>Release a semaphore taken with TryTakeSemaphore (write free/0).</summary>
        void ReleaseSemaphore(uint byteAddress);

        /// <summary>
        /// Emulator byte address of the X500DF GLOBAL mailbox header (X5SEM@0,
        /// X5HEN@3, X5FYL@4, X5MXF@5, X5FIF ring base@6-7 [NPL-V]) — the structure
        /// GIVEINT's answer-side ring insert operates on. 0 = not applicable
        /// (ND500 generation has no shared-memory header; the servicer must not
        /// touch ring/semaphore paths when this is 0).
        /// </summary>
        uint MailboxHeaderBase { get; }

        /// <summary>
        /// Emulator byte address of THIS CPU's per-CPU extension block (X5BEX@0,
        /// X5ACT@word 5, X5PRO@word 6, X5CLR@10B, X5CCL@11B [NPL-V]; stride 200B
        /// words) — the block the microcode's srf[0o2017] points at. 0 = not
        /// applicable (ND500).
        /// </summary>
        uint CpuExtensionBlockBase { get; }

        /// <summary>
        /// The base BYTE address of the guest's Physical Segment Table, or false
        /// when the host cannot supply it.
        /// <para>On an ND500 this is not a register the microcode owns -
        /// SINTRAN allocates the table (System Monitor memory configuration) and
        /// PATCHES the base into the control store before micro-start, so the
        /// value lives in the loaded microprogram. MEASURED 2026-08-23 on a real
        /// boot: control-store word <c>007771B</c> carries it in its LARG field
        /// (bits 31-0, i.e. parts 1 and 0):</para>
        /// <code>
        /// CS 007771 hi=123A330D9800000F mid=5000080000000003 arg=5000
        ///           larg=00035000 (650000B)
        /// </code>
        /// <para>0o650000 is character-for-character what the ND-500 Monitor's
        /// MEMORY-CONFIGURATION prints as "Physical segment table ... ND-500 word
        /// 000650000", and the on-disk CONT-STORE-10611 has LARG=0 in that word -
        /// so it is one of the words SINTRAN patches after the download.</para>
        /// <para>The microcode uses it at <c>012025B</c> (index := AL#17+AL#17)
        /// then <c>007771B</c> (<c>DP := LARG + index</c>), which is how the
        /// address 0x35014 in the log is formed.</para>
        /// <para>Default: not available. Only the ND500 3022/5015 host, which
        /// owns the control store, can answer.</para>
        /// </summary>
        bool TryGetPhysicalSegmentTableBase(out uint byteBase)
        {
            byteBase = 0;
            return false;
        }

        /// <summary>
        /// The base BYTE address of the ND-500 REGISTER BLOCK - the area the
        /// per-process context blocks live in - or false when unavailable.
        /// <para>Patched by SINTRAN into the control store exactly like the PST
        /// base, two words along. MEASURED 2026-08-23 on a real boot:</para>
        /// <code>
        /// CS 007771 ... larg=00035000 (650000B)   physical segment table
        /// CS 007773 ... larg=00025000 (450000B)   register block
        /// </code>
        /// <para>Those are character-for-character the two values the ND-500
        /// Monitor's MEMORY-CONFIGURATION prints ("ND-500 register block ...
        /// ND-500 word 000450000"), and the context blocks were measured at
        /// 0x25100 and 0x25200 - i.e. base + 0x100 + 0x100*X5CPU.</para>
        /// </summary>
        bool TryGetContextBlockAreaBase(out uint byteBase)
        {
            byteBase = 0;
            return false;
        }
    }
}
