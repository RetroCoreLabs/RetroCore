//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Buses.NDBus.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    // What the message servicer needs from the card (IServicerHost).
    public partial class NDBusND500IF
    {
        #region IServicerHost (the 3022 as the servicer's classic-generation bus host)

        // Explicit implementations delegate to the existing private helpers so the
        // memory-access behavior is byte-for-byte the pre-extraction one.

        ushort IServicerHost.ReadNd100Word(uint byteAddress) => ReadNd100Word(byteAddress);

        void IServicerHost.WriteNd100Word(uint byteAddress, ushort value) => WriteNd100Word(byteAddress, value);

        // ND-500 address 0 = the MPM window start (MEM-CONF: ND-100 page 4100B) -
        // the 13B/14B RESIRD/RESIWR mapping this engine has always used.
        uint IServicerHost.Nd500AddressBase => SharedMemoryStart;

        // ND500 3022: X5BEX / LINK are 24-bit ND-100 WORD addresses (MAR convention). byte = word<<1.
        // (Unchanged from the previous inline ProcessChain behaviour; the octobus host differs.)
        uint IServicerHost.ResolveMailboxLink(uint linkValue) => (linkValue & 0xFFFFFF) << 1;

        /// <summary>
        /// Managed thread id of the thread synchronously inside the servicer's
        /// chain walk (0 = none) - answers written ON THAT THREAD complete via
        /// the return value, not via AnswerWritten (M1: asynchronous stop
        /// answers DO complete here). THREAD-IDENTITY, not a bool, per
        /// validation flag 1a (bus session 2026-07-17): with a plain bool, a
        /// CPU-thread stop landing while the IOX thread is mid-ProcessChain for
        /// a DIFFERENT message would see "in sync" and silently skip its
        /// completion - a lost level-12 wakeup. Comparing the calling thread's
        /// id suppresses completion only for answers that are genuinely part of
        /// the synchronous activate.
        /// </summary>
        private int _syncMailboxThreadId;

        // ND500 3022 completion has TWO shapes:
        //  - synchronous (the activate itself answered): driven by the
        //    ProcessMessage return value in ExecuteND500Operation - AnswerWritten
        //    is a no-op there (pre-M1 behavior, unchanged).
        //  - asynchronous (M1 answer-at-stop: a MON/trap stop answers the
        //    process's activation message OUTSIDE any activate): THIS is where
        //    finished + level 12 must fire - the microcode's MSG_END -> TAG-OUT
        //    completion made explicit.
        void IServicerHost.AnswerWritten(uint messageByteAddress)
        {
            if (System.Threading.Volatile.Read(ref _syncMailboxThreadId) != System.Environment.CurrentManagedThreadId)
            {
                SetOperationComplete();
            }
        }

        void IServicerHost.ServicerLog(string message) => Log(message);

        // DIAGNOSTIC [Ronny 2026-09-12]: full shared-memory read+write trace for the duration of one
        // forwarded MON call. Armed by the servicer on a 412B forward, disarmed on its answer, so the
        // ring holds EXACTLY what SINTRAN's connect handler reads/writes in shared memory during the
        // call. No window filter (FilterHi via EnableWindow(0, ~0) admits every address), so it
        // sidesteps the MPM offset-vs-machine address-basis question. Dumped via _mpmTrace.Dump().
        void IServicerHost.SetMonWindowMpmTrace(bool on)
        {
            if (_mpmTrace == null) return;
            if (on)
            {
                _mpmTrace.SetCapacity(524288);

                // INDEX-REGION READ+WRITE mode (RETROCORE_ND500_MONWIN_IDXWIN=1): NARROW windows over
                // seg-5 index entries 8..15 in BOTH address views - the ND-500 read view (MPM offset
                // 0x35010..0x35020, where FINDX loads entry 9=0x35012 / entry 14=0x3501C) and the
                // ND-100 write view (window 0x455010..0x455020, where the connect wrote entry 14). This
                // captures BOTH FINDX's index READS and the connect's WRITES for those entries, WITHOUT
                // the WAITF poll flood (its 0x_004 addresses are outside these windows). It splits the
                // read-path fork [2026-09-12]: does FINDX load 0x3501C and get 0x4FD8 (=> multi-level
                // walk to an empty level-2), or load a different cell / get 0 (=> read aliasing)?
                if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("RETROCORE_ND500_MONWIN_IDXWIN")))
                {
                    // NARROW index windows (entries 8..15) only. A WIDE descriptor-region window over
                    // the register block (0x445000 size 0x1000) with reads+writes OOM'd the test host
                    // 2026-09-12 - the swapper hammers that region, filling the 524288 ring and
                    // allocating per entry until the testhost died. The STATE the swapper gates on is
                    // captured live and capped instead via RETROCORE_ND500_STATEGATE_PCS (CpuND500), so
                    // this window stays small.
                    _mpmTrace.CaptureReads = true;
                    _mpmTrace.CaptureWrites = true;
                    _mpmTrace.EnableWindow(0x35010u, 0x10u);   // ND-500 read view, entries 8..15
                    _mpmTrace.AddWindow(0x455010u, 0x10u);     // ND-100 window write view, entries 8..15
                }
                else
                {
                    // WRITES-ONLY, WHOLE-MPM (default). Measured 2026-09-12: reads flooded the window
                    // (~4.7M accesses, ~97% a WAITF-style poll spin) and wrapped the ring, flushing the
                    // connect. Writes are ~2.8% (~130k), which fit the ring without wrapping. Reads
                    // opt-in via RETROCORE_ND500_MONWIN_READS=1 (will wrap unless region-filtered - use
                    // MONWIN_IDXWIN for the targeted index read/write view instead).
                    bool captureReads = !string.IsNullOrEmpty(
                        System.Environment.GetEnvironmentVariable("RETROCORE_ND500_MONWIN_READS"));
                    _mpmTrace.CaptureReads = captureReads;
                    _mpmTrace.CaptureWrites = true;
                    _mpmTrace.EnableWindow(0u, 0xFFFFFFFEu); // effectively no window: capture ALL accesses
                }
            }
            else
            {
                _mpmTrace.Disable();
            }
        }

        // ND500 3022: SINTRAN's ND500 driver has no X5SEM semaphore and no
        // X500DF shared structures (5000/octobus only) - plain implementation is
        // correct here because nothing contends; the octobus station implements
        // these with Interlocked against its backing array (contract flag (a)).
        bool IServicerHost.TryTakeSemaphore(uint byteAddress)
        {
            ushort v = ReadNd100Word(byteAddress);
            if (v != 0)
                return false;
            WriteNd100Word(byteAddress, 0xFFFF); // taken marker (host-internal convention)
            return true;
        }

        void IServicerHost.ReleaseSemaphore(uint byteAddress) => WriteNd100Word(byteAddress, 0);

        // Not applicable on ND500 (see IServicerHost docs): the servicer must
        // skip ring/semaphore paths when these are 0.
        uint IServicerHost.MailboxHeaderBase => 0;
        uint IServicerHost.CpuExtensionBlockBase => 0;

        #endregion
    }
}
