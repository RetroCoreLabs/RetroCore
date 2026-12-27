//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading;
using RetroCore.CPU.Microcode.ND5000UC;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// Gives the microword <see cref="CpuND5000UC"/> the RUN-THREAD LIFECYCLE the octobus station
    /// drives, so a real microcode CPU can be attached where the functional <c>CpuND500</c>
    /// normally goes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="INd500ProcessCpu"/> was written with this adapter in mind - its own docs name
    /// it - and deliberately excludes the process/MON/trap/MMU members, because those belong to
    /// the C# servicer model that the microcode REPLACES. This class implements only the five
    /// lifecycle members.
    /// </para>
    /// <para><b>How "park" differs from the functional CPU</b></para>
    /// The functional CPU parks by setting <c>StopMode.WAIT</c> in its register file; the
    /// microword CPU has no such bit. Here "park" means the tick loop stops calling
    /// <see cref="CpuND5000UC.Tick"/> and waits on a doorbell. The loop also parks by itself when
    /// the microcode stops the CPU (<c>State.Stopped != 0</c>, which is what a MON call does
    /// after the sink takes it) - so a MON stop and an explicit park converge on the same state,
    /// and a restart clears <c>State.Stopped</c> and rings the doorbell to leave it.
    /// </para>
    /// <para><b>Threading</b></para>
    /// The whole no-reentrancy argument the octobus station rests on requires that
    /// <c>DrainDoorbells</c> runs ONLY on this thread, at park time. That is why
    /// <see cref="OnRunThreadPark"/> is invoked from inside the loop, immediately before the
    /// wait, and never from the ND-100 device thread.
    /// </remarks>
    public sealed class CpuND5000Adapter : INd500ProcessCpu
    {
        private readonly CpuND5000UC _cpu;

        // Doorbell for the parked loop. Auto-reset: one Set releases exactly one wait, which is
        // the "kick" semantic the station's MailboxDoorbell has.
        private readonly AutoResetEvent _doorbell = new AutoResetEvent(false);

        private Thread _thread;
        private volatile bool _stopRequested;
        private volatile bool _parked;

        /// <summary>
        /// Creates the adapter around a CPU that has already had its control store, memory and
        /// ACCP wired.
        /// </summary>
        /// <param name="cpu">The microword CPU to drive.</param>
        /// <exception cref="ArgumentNullException">The CPU is null.</exception>
        public CpuND5000Adapter(CpuND5000UC cpu)
        {
            _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));
        }

        /// <summary>The CPU this adapter drives.</summary>
        public CpuND5000UC Cpu => _cpu;

        /// <summary>
        /// Microword ticks executed since the run thread started. Diagnostic only - a run that
        /// is stuck and a run that is legitimately parked both look idle from outside, and this
        /// tells them apart.
        /// </summary>
        public long Ticks;

        /// <inheritdoc />
        public Action OnRunThreadPark { get; set; }

        /// <inheritdoc />
        /// <summary>
        /// DIAGNOSTIC ND-500 P-watch (2026-09-07). When <see cref="MacroPcWatchHit"/> is set, the
        /// run loop fires it with <c>Regs.P</c> at every macro-instruction RETIREMENT boundary
        /// (the G,OOPS fetch flag) whose P is in <see cref="MacroPcWatch"/>. Only per-macro hook
        /// that works on the microword CPU: the swapper's nine "w1 := $2067" (EILPHSNO) sites are
        /// ND-500 code addresses the ND-100 PC watch cannot see, and a value-write watch catches
        /// only the SPILL of 0x437, not the LOAD. Null = one flag test per retired instruction.
        /// </summary>
        public System.Collections.Generic.HashSet<uint> MacroPcWatch { get; set; }

        /// <summary>Fired with <c>Regs.P</c> when a retired instruction's P is in <see cref="MacroPcWatch"/>.</summary>
        public Action<uint> MacroPcWatchHit { get; set; }

        /// <summary>
        /// RANGE variant of the P-watch. Exact-address matching at the G,OOPS boundary systematically
        /// misses, because P there is the NEXT instruction and lands on addresses the caller cannot
        /// enumerate up front. When <see cref="MacroPcRangeHi"/> &gt; <see cref="MacroPcRangeLo"/>,
        /// <see cref="MacroPcWatchHit"/> also fires whenever a retired instruction's P falls in
        /// [Lo, Hi). Cheap: one range test per retired instruction when armed.
        /// </summary>
        public uint MacroPcRangeLo { get; set; }

        /// <summary>Exclusive upper bound of the P-watch range; see <see cref="MacroPcRangeLo"/>.</summary>
        public uint MacroPcRangeHi { get; set; }

        /// <summary>DIAGNOSTIC: count of G,OOPS retirement boundaries seen while a watch was armed.
        /// Zero means the mechanism never ran (wrong thread / GoopsFlag never set), NOT that the
        /// watched code was not reached - the two must not be confused.</summary>
        public long MacroPcBoundariesSeen;

        /// <summary>DIAGNOSTIC: count of retirements whose P fell in the armed range.</summary>
        public long MacroPcRangeHits;

        /// <inheritdoc />
        public bool RunThreadActive => _thread != null && _thread.IsAlive;

        /// <inheritdoc />
        public void StartRunThread(string name = "ND500-CPU")
        {
            if (RunThreadActive)
            {
                return;   // idempotent, per the interface contract
            }
            _stopRequested = false;
            _thread = new Thread(RunThreadBody)
            {
                IsBackground = true,
                Name = name,
            };
            _thread.Start();
        }

        /// <inheritdoc />
        public void StopRunThread(int joinTimeoutMs = 5000)
        {
            _stopRequested = true;
            _doorbell.Set();          // release the loop if it is parked
            Thread t = _thread;
            if (t != null && t.IsAlive)
            {
                t.Join(joinTimeoutMs);
            }
            _thread = null;
        }

        /// <inheritdoc />
        public void WakeRunThread()
        {
            _parked = false;
            _doorbell.Set();
        }

        /// <inheritdoc />
        public void ParkOnIdle()
        {
            _parked = true;
        }

        /// <summary>
        /// The tick loop: run microwords while the CPU is live, park when it stops or is asked
        /// to, and drain the station's doorbells on the way into each park.
        /// </summary>
        private void RunThreadBody()
        {
            while (!_stopRequested)
            {
                if (_parked || _cpu.State.Stopped != 0)
                {
                    // The ONLY legal place to drain: this thread, at park time.
                    Action park = OnRunThreadPark;
                    if (park != null)
                    {
                        park();
                    }
                    // Re-check after the drain - a doorbell handled inside it may have started a
                    // process, and waiting now would sleep through work that is already ready.
                    if (!_stopRequested && (_parked || _cpu.State.Stopped != 0))
                    {
                        _doorbell.WaitOne(ParkPollMs);
                    }
                    continue;
                }

                _cpu.Tick();
                Ticks++;

                // ND-500 P-watch: fire at the macro-instruction retirement boundary (G,OOPS),
                // so P is the address of the instruction that just retired. Cheap: the flag test
                // gates the HashSet lookup, and both are skipped entirely when no watch is armed.
                var watch = MacroPcWatch;
                bool rangeArmed = MacroPcRangeHi > MacroPcRangeLo;
                if ((watch != null || rangeArmed) && _cpu.Regs.GoopsFlag != 0)
                {
                    MacroPcBoundariesSeen++;
                    uint p = _cpu.Regs.P;
                    bool hit = watch != null && watch.Contains(p);
                    if (rangeArmed && p >= MacroPcRangeLo && p < MacroPcRangeHi)
                    {
                        MacroPcRangeHits++;
                        hit = true;
                    }
                    if (hit)
                    {
                        MacroPcWatchHit?.Invoke(p);
                    }
                }
            }
        }

        /// <summary>
        /// Park wait timeout. A bounded wait rather than an infinite one so a doorbell that is
        /// rung between the stop-check and the wait cannot hang the thread; the cost is one
        /// wakeup per interval on a fully idle CPU.
        /// </summary>
        private const int ParkPollMs = 20;
    }
}
