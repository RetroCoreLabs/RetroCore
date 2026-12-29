//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;

namespace RetroCore.CPU.ND500.Servicer
{
    // The trial where a process waits until its page is in memory.
    public sealed partial class Nd500CpuProcessBridge
    {
        // ─────────────────────────────────────────────────────────────────────────
        // PAGE-IN COUPLING (RETROCORE_ND500_PAGEIN_COUPLE, env-gated OFF by default).
        //
        // Root cause (measured end-to-end with peer nd500uc-b3, 2026-09-10): the guest ND-500
        // swapper (process PS=3) populates a faulted segment's page-table entries in a LATE BATCH,
        // well after the faulter (e.g. CONVERT-DOM, PS=10) is resumed and re-executes its faulting
        // instruction. Without coupling, the faulter re-faults before the populate lands, churns
        // SINTRAN with repeated page-fault messages (measured: 16 page-ins for 7 pages), and SINTRAN
        // gives up with "NO SUCH PAGE". The read-only segment survives only by ordering luck.
        //
        // FIX: when a process parks on a PS_ASI page-not-present fault, register the PTE it waits on
        // (HOOK 2). Gate its resume on that PTE actually becoming present (HOOK 3) - hold it parked
        // instead of letting it re-fault and churn. Re-check waiters whenever any process stops
        // (HOOK 4): the swapper's stop after its populate burst clears the wait so the next resume
        // proceeds. A per-wait bound falls back to the old behaviour if the PTE never appears, so a
        // stale registration can never deadlock (never worse than today).
        // ─────────────────────────────────────────────────────────────────────────
        internal static bool PageWaitTrialIsOn => _pageinCouple;
        private static readonly bool _pageinCouple =
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RETROCORE_ND500_PAGEIN_COUPLE"))
            && Environment.GetEnvironmentVariable("RETROCORE_ND500_PAGEIN_COUPLE") != "0";

        /// <summary>X5Cpu -> (PTE physical address it is parked waiting on, remaining re-check bound).</summary>
        private readonly System.Collections.Generic.Dictionary<int, (uint PteAddr, int Left)> _pageinWaits
            = new System.Collections.Generic.Dictionary<int, (uint, int)>();

        /// <summary>Re-checks (process-stops) to hold a faulter parked before giving up the gate and
        /// letting it resume anyway (= the old churn/NO-SUCH-PAGE path, never worse than today).</summary>
        private const int PageinWaitMaxRechecks = 4096;

        // MEASURED (peer convFB, the "now present after N recheck(s)" log): a legit disk-backed fn2
        // page-in clears its wait in 2-3 RE-CHECKS (an earlier "~18" was BRIDGE EVENTS, not rechecks -
        // several bridge events pass per recheck). Kept as a reference for tuning PageinWaitMaxRechecks.

        /// <summary>x5cpu -&gt; station-poll count since its wait parked. Separate from the stop-driven
        /// Left counter because the two are driven by different clocks and must not share state.</summary>
        private readonly System.Collections.Generic.Dictionary<int, int> _pageinPollCounts
            = new System.Collections.Generic.Dictionary<int, int>();

        /// <summary>DIAGNOSTIC one-shot: proves whether the station-write hook actually reaches
        /// OnStationPollTick (and on which bridge instance / with what wait set). Remove once green.</summary>
        private bool _onStationPollTickEverLogged;

        /// <summary>The bridge whose page-in coupling is currently active. A station-write poll can
        /// arrive on a DIFFERENT NDBus interface instance than the one servicing the CPU - there are two
        /// station classes (OctobusND5000Station and NDBusND500IF), each with its OWN servicer and its
        /// own AttachRealCpu bridge, and the ND-100's 3022 status/control writes were landing on a bridge
        /// with an empty _pageinWaits (diagnostic: couple=True waits=0) while the servicing bridge held
        /// the real wait. Routing through servicer.ProcessHost cannot bridge that (separate servicers).
        /// So the servicing bridge publishes itself HERE when it registers a wait, and any station write
        /// drives THIS one. With several ND-5000 CPUs each CPU has a bridge of its own and each
        /// can hold a wait, so this is every bridge that has registered one, not the last one:
        /// a single slot let the newest bridge take the poll away from the others. Replaced
        /// whole under <see cref="s_couplingLock"/> and read without it.</summary>
        private static Nd500CpuProcessBridge[] s_couplingBridges = new Nd500CpuProcessBridge[0];
        private static readonly object s_couplingLock = new object();

        private static void PublishCouplingBridge(Nd500CpuProcessBridge bridge)
        {
            lock (s_couplingLock)
            {
                Nd500CpuProcessBridge[] now = s_couplingBridges;
                if (System.Array.IndexOf(now, bridge) >= 0) return;
                var next = new Nd500CpuProcessBridge[now.Length + 1];
                System.Array.Copy(now, next, now.Length);
                next[now.Length] = bridge;
                System.Threading.Volatile.Write(ref s_couplingBridges, next);
            }
        }

        /// <summary>DIAGNOSTIC: total station-write poll calls, to log the cadence every N calls.</summary>
        internal static long s_pollCallCount;

        /// <summary>DIAGNOSTIC one-shot: emits a BUILD MARKER on the first RegisterPageinWait so a run's
        /// trail proves WHICH coupling binary is loaded (stale-DLL trap guard). If the marker line is
        /// absent from a run, the built binary does not contain these edits.</summary>
        private static bool s_buildMarkerLogged;

        /// <summary>Drive the active coupling's poll fallback from a station register WRITE on ANY
        /// NDBus interface instance (see <see cref="s_couplingBridges"/>). No-op when no coupling
        /// is active.</summary>
        internal static void PollActiveCouplingFromStationWrite()
        {
            Nd500CpuProcessBridge[] bridges = System.Threading.Volatile.Read(ref s_couplingBridges);
            long n = ++s_pollCallCount;
            for (int i = 0; i < bridges.Length; i++)
            {
                Nd500CpuProcessBridge b = bridges[i];
                // DIAGNOSTIC every 512 calls: proves the write hook keeps calling us through the spin (count
                // climbs), the active bridge stays set (not null/stale), and whether its wait set includes
                // the parked seg9 wait - splitting "hook stops firing" vs "bridge stale" vs "increment bug".
                if ((n % 512) == 0)
                    b.NoteMonCall($"  PAGEIN-COUPLE: station-write poll-tick #{n}, activeBridge=set, waits={b._pageinWaits.Count}");
                b.OnStationPollTick();
            }
        }

        /// <summary>RELEASE a still-absent held wait after this many STATION POLLS with no page-in, so the
        /// faulter resumes the normal way (it no longer demand-zeroes the page - that hack was removed
        /// 2026-09-18, see CpuND500.GrowableSegments.cs). The history of the number follows.
        /// The stop-driven RecheckPageinWaits freezes once the convert parks (process stops cease while
        /// the swapper spins), so the reliable driver is the octobus station poll, which keeps ticking
        /// through the spin (~1 STATUS read / 120 ND-100 instrs, thousands available). MEASURED (peer
        /// convWIN): ONE legit disk-backed page-in spans ~180-210 station polls, so 1000 is a ~5x margin
        /// MEASURED refinement: legit disk-backed page-ins now clear via the STOP path ("2-3 recheck(s)")
        /// and never accrue meaningful station polls, so the ONLY wait that ever reaches a high station-
        /// poll count is the genuinely-stuck FRESH output page - there is NO legit wait competing, so a
        /// low N has no false-positive risk. And the EFFECTIVE accrual is only ~30/min (the tick fires
        /// millions of times but most reads catch _pageinWaits transiently empty across the 3022-write /
        /// octobus-servicer thread boundary and skip), so a high N is unreachable in a run: at N=1000 the
        /// seg9 wait reached only ~512 in 16 min and never fired. 256 is provably reachable (seg9 hit 256
        /// this run) and safe. Retune from the logged poll count on the release line.</summary>
        private const int PageinReleaseAfterPolls = 256;

        /// <summary>Serializes ALL access to _pageinWaits / _pageinPollCounts across the two threads that
        /// touch the coupling: the octobus servicer thread (RegisterPageinWait / RecheckPageinWaits /
        /// PageinGateHoldsResume) and the ND-100 3022-register-WRITE thread (OnStationPollTick via the
        /// static station-write hook). Without it the write thread read STALE state - it missed the
        /// servicer's REMOVAL of a backed page's wait after its page-in landed, kept counting the stale
        /// wait to N, and (when the since-removed demand-zero fallback existed) zeroed an already-paged-in
        /// page (corruption). Held briefly (dict ops + a physical PTE read).</summary>
        private readonly object _pageinLock = new object();

        /// <summary>HOOK 2: record the PTE the just-parked process is waiting on, after a PS_ASI
        /// page-not-present fault. Physical PTE address from the MMU latch, so the presence re-check
        /// needs no context. No-op unless the coupling is enabled and the latch is a real not-present.</summary>
        private void RegisterPageinWait()
        {
            if (!_pageinCouple || _loadedX5Cpu < 0) return;
            if (!s_buildMarkerLogged)
            {
                s_buildMarkerLogged = true;
                NoteMonCall("  PAGEIN-COUPLE BUILD-MARKER rev-C: ND-100-instruction-loop driver (every 512 instrs) + lock + TryEnter + no Count pre-check. If this line is ABSENT from a run, the binary is STALE (these edits did not compile in).");
            }
            uint pte = cpu.LastPageFaultPteAddress;
            if (pte == 0) return;                       // not a PS_ASI not-present fault
            bool parked = false;
            lock (_pageinLock)
            {
                if (cpu.IsPtePresent(pte)) return;      // already populated - nothing to wait for
                _pageinWaits[_loadedX5Cpu] = (pte, PageinWaitMaxRechecks);
                PublishCouplingBridge(this);            // publish THIS servicing bridge so a station write on any interface instance drives it
                parked = true;
            }
            if (parked)
                NoteMonCall($"  PAGEIN-COUPLE: X5CPU={_loadedX5Cpu} parks waiting on PTE@0x{pte:X8}");
        }

        /// <summary>HOOK 3: true when this resume must STAY PARKED because the process is waiting on a
        /// PTE the swapper has not populated yet. Releases (unregisters) the wait once the PTE is
        /// present so the resume then proceeds normally.</summary>
        private bool PageinGateHoldsResume(int x5cpu)
        {
            if (!_pageinCouple) return false;
            lock (_pageinLock)
            {
                if (!_pageinWaits.TryGetValue(x5cpu, out var w)) return false;
                if (cpu.IsPtePresent(w.PteAddr))
                {
                    _pageinWaits.Remove(x5cpu);
                    _pageinPollCounts.Remove(x5cpu);
                    NoteMonCall($"  PAGEIN-COUPLE: PTE@0x{w.PteAddr:X8} present, releasing X5CPU={x5cpu} to resume");
                    return false;
                }
                NoteMonCall($"  PAGEIN-COUPLE: PTE@0x{w.PteAddr:X8} still absent, holding X5CPU={x5cpu} parked");
                return true;
            }
        }

        /// <summary>HOOK 4: on any process stop, drop a wait whose PTE the swapper has now populated
        /// (so the next resume of that process proceeds), and time out a wait whose PTE never appears
        /// (fall back to the old resume). Context-switch-free, so it is safe to call mid-stop.</summary>
        private void RecheckPageinWaits()
        {
            if (!_pageinCouple) return;
            lock (_pageinLock)
            {
                if (_pageinWaits.Count == 0) return;
                System.Collections.Generic.List<int> drop = null;
                foreach (var kv in _pageinWaits)
                {
                    int elapsed = PageinWaitMaxRechecks - kv.Value.Left;   // re-checks since this wait registered
                    if (cpu.IsPtePresent(kv.Value.PteAddr))
                    {
                        // A real swapper page-in landed - clear the wait AND its poll count under the lock,
                        // so the station-write poll thread SEES the clear and never counts a stale wait for
                        // this (now-backed) page. This is the fix for the cross-thread false positive.
                        (drop ??= new System.Collections.Generic.List<int>()).Add(kv.Key);
                        _pageinPollCounts.Remove(kv.Key);
                        NoteMonCall($"  PAGEIN-COUPLE: PTE@0x{kv.Value.PteAddr:X8} now present after {elapsed} recheck(s), clearing wait for X5CPU={kv.Key} (next resume proceeds)");
                    }
                    else if (kv.Value.Left <= 1)
                    {
                        (drop ??= new System.Collections.Generic.List<int>()).Add(kv.Key);
                        _pageinPollCounts.Remove(kv.Key);
                        NoteMonCall($"  PAGEIN-COUPLE: wait for X5CPU={kv.Key} timed out after {elapsed} recheck(s) (PTE never populated), falling back to normal resume");
                    }
                    else
                    {
                        _pageinWaits[kv.Key] = (kv.Value.PteAddr, kv.Value.Left - 1);
                    }
                    // NOTE: the poll-count release is driven from OnStationPollTick, not from here -
                    // stop-driven rechecks freeze once the convert parks and stops cease, while the
                    // station-write poll keeps ticking through the spin.
                }
                if (drop != null)
                    foreach (int x5 in drop) _pageinWaits.Remove(x5);
            }
        }

        /// <summary>POLL-DRIVEN fallback driver, called from the octobus station poll (the ND-100's
        /// STATUS-register reads), which keeps ticking through the whole spin - unlike RecheckPageinWaits,
        /// which is stop-driven and freezes once the convert parks and process stops cease. For each held
        /// wait it clears the wait if a page-in has landed, else counts station polls and RELEASES the wait
        /// once no page-in came within PageinReleaseAfterPolls polls, so the faulter resumes the normal way
        /// (it used to demand-zero the page there; removed 2026-09-18). Logs on the clear and the release.
        /// Runs under the WAIT-parked invariant on the ND-100 path, the same lock-free context the coupling
        /// already mutates _pageinWaits + page tables from today.</summary>
        public void OnStationPollTick()
        {
            if (!_onStationPollTickEverLogged)
            {
                _onStationPollTickEverLogged = true;
                NoteMonCall($"  PAGEIN-COUPLE: OnStationPollTick FIRST invocation (couple={_pageinCouple}, waits={_pageinWaits.Count}) - the station-write hook reaches the coupling");
            }
            if (!_pageinCouple) return;
            // NO lock-free Count pre-check here. A racy _pageinWaits.Count read does NOT see the servicer
            // thread's ADD of a wait (cross-thread, no memory barrier), so it read a STALE 0 and skipped
            // EVERY tick - the seg9 accrual then never climbed (measured: the racy "waits=0 on 7/8 ticks"
            // is that same stale read). TryEnter below already makes this path NON-BLOCKING (so there is
            // no boot-time contention to avoid), and the Count check UNDER the lock is memory-consistent
            // (it sees the wait), so we rely on that instead of a stale pre-check.
            // NON-BLOCKING on the hot per-write path: if the servicer thread currently holds the lock
            // (it is clearing boot-time source-read waits - there are always ~34 at boot, so Count!=0 does
            // NOT keep us off the lock), SKIP this tick rather than BLOCK the octobus WRITE thread.
            // Blocking here shifted the ND-100/ND-500 boot timing and flipped the convert off its one-shot
            // device-0 read onto the interactive input path (4 flakes in a row began exactly at the
            // blocking-lock builds). A skipped tick is harmless - it only slightly slows the stuck-page
            // accrual and N=256 has margin (a racy skip is already established safe). The servicer side
            // (RegisterPageinWait / RecheckPageinWaits / PageinGateHoldsResume) keeps the BLOCKING lock.
            if (!System.Threading.Monitor.TryEnter(_pageinLock))
                return;
            try
            {
                // The lock makes the reads CONSISTENT with the servicer thread's mutations - it now sees
                // the servicer's clear of a backed page's wait. Keep the no-clear-on-empty invariant:
                // never wipe the per-PTE counts on a transient read; a count is removed only when its
                // PTE resolves (present) or the wait is released. On empty, skip this tick.
                if (_pageinWaits.Count == 0) return;
                System.Collections.Generic.List<int> drop = null;
                foreach (var kv in _pageinWaits)
                {
                    int x5 = kv.Key;
                    uint pte = kv.Value.PteAddr;
                    if (cpu.IsPtePresent(pte))
                    {
                        int seen = _pageinPollCounts.TryGetValue(x5, out var q) ? q : 0;
                        (drop ??= new System.Collections.Generic.List<int>()).Add(x5);
                        _pageinPollCounts.Remove(x5);
                        NoteMonCall($"  PAGEIN-COUPLE: PTE@0x{pte:X8} now present after {seen} station poll(s), clearing wait for X5CPU={x5} (next resume proceeds)");
                        continue;
                    }
                    int polls = (_pageinPollCounts.TryGetValue(x5, out var p) ? p : 0) + 1;
                    if (polls >= PageinReleaseAfterPolls)
                    {
                        // No page-in came: stop holding this faulter and let it resume the normal way.
                        // Nothing is written to the page table here - SINTRAN owns that. One per tick.
                        (drop ??= new System.Collections.Generic.List<int>()).Add(x5);
                        _pageinPollCounts.Remove(x5);
                        NoteMonCall($"  PAGEIN-COUPLE: PTE@0x{pte:X8} still absent after {polls} station poll(s) (no page-in), releasing X5CPU={x5} to resume normally");
                        break;
                    }
                    _pageinPollCounts[x5] = polls;
                    // DIAGNOSTIC: log the accrual every 256 polls so a run SHOWS the held wait's count
                    // climbing toward the threshold (else it is invisible until the release).
                    if ((polls & 0xFF) == 0)
                        NoteMonCall($"  PAGEIN-COUPLE: X5CPU={x5} PTE@0x{pte:X8} still held, {polls} station poll(s) accrued (of {PageinReleaseAfterPolls}); waits={_pageinWaits.Count}");
                }
                if (drop != null)
                    foreach (int x5 in drop) _pageinWaits.Remove(x5);
            }
            finally
            {
                System.Threading.Monitor.Exit(_pageinLock);
            }
        }
    }
}
