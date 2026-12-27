//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// The RUN-THREAD LIFECYCLE seam of an ND-500/5000 CPU as the octobus attach path
    /// drives it (Track B, TRACKB-SHARED-ND500-CPU-INTERFACE-DESIGN-2026-07-21.md §3/§7).
    ///
    /// This is the second, smaller interface (alongside the transport-oriented
    /// <see cref="IND500Cpu"/>) that lets the octobus station / machine attach a CPU object
    /// that is NOT the concrete functional <c>CpuND500</c> — specifically a
    /// <c>CpuND5000Adapter</c> wrapping the real microword CPU. The functional
    /// <c>CpuND500</c> implements every member here already; the adapter maps them onto its
    /// own tick loop (there is no ND-500 <c>StopMode.WAIT</c> in the microcode model, so
    /// "park" becomes "hold the tick loop" — see <see cref="ParkOnIdle"/>).
    ///
    /// It deliberately excludes the PROCESS / MON / TRAP / MMU members
    /// (<c>StartProcessFrom*</c>, <c>MonitorCallSink</c>, <c>TrapSink</c>,
    /// <c>MapExistingPhysicalRegion</c>, virtual-memory, register write-backs): those belong
    /// to the C# servicer/bridge model that the microcode CPU REPLACES, so they must never be
    /// driven against the microcode CPU. They stay concrete on <c>CpuND500</c> and are only
    /// reachable through the functional <c>Nd500CpuProcessBridge</c>.
    /// </summary>
    public interface INd500ProcessCpu
    {
        /// <summary>
        /// Start the CPU's host run thread (full host speed, flag-driven). Idempotent.
        /// On the functional CPU this starts the RunThreadBody idle/execute loop; on the
        /// microcode adapter it starts a loop that calls <c>Tick()</c> so the microcode's
        /// own IDLE poll runs.
        /// </summary>
        void StartRunThread(string name = "ND500-CPU");

        /// <summary>Cooperative shutdown of the run thread: request, wake, join (bounded).</summary>
        void StopRunThread(int joinTimeoutMs = 5000);

        /// <summary>
        /// Doorbell: wake a parked run thread (mailbox activation, kick, restart). The caller
        /// must have cleared the parked/stop state first, otherwise the thread just re-parks.
        /// </summary>
        void WakeRunThread();

        /// <summary>True while the run thread is alive.</summary>
        bool RunThreadActive { get; }

        /// <summary>
        /// An idle-park iteration hook, called each time the run thread parks (e.g. the octobus
        /// host drains its doorbell ring here). May be null.
        /// </summary>
        Action OnRunThreadPark { get; set; }

        /// <summary>
        /// Park the CPU in its IDLE state so the run thread spins no macro/micro work until a
        /// doorbell. On the functional <c>CpuND500</c> this sets <c>regs.stopMode = WAIT</c>
        /// (the microcode's IDLE shape) only when currently running; on the microcode adapter
        /// it holds the tick loop. Replaces the raw <c>regs.stopMode = WAIT</c> pokes so the
        /// two CPU models can honour "park" differently. A taken start/activation clears it.
        /// </summary>
        void ParkOnIdle();
    }
}
