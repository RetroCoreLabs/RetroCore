//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    // Finds the mailbox in the shared memory by watching what SINTRAN writes there.
    public partial class OctobusND5000Station
    {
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
    }
}
