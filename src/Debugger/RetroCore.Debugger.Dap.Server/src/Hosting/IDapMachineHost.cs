//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Dap.Server.Hosting
{
    /// <summary>
    /// Work on the machine that must not run beside the machine itself.
    /// </summary>
    public delegate void DapMachineWork();

    /// <summary>
    /// The program that runs the machine, as the debugger sees it.
    /// </summary>
    /// <remarks>
    /// A client's request comes in on a thread of its own while the machine runs on another. The host
    /// lets the two take turns, so a request never sees half an instruction and never reads a list the
    /// CPU is changing.
    /// </remarks>
    public interface IDapMachineHost
    {
        /// <summary>
        /// Gets whether the host is running the machine's instructions, slice after slice.
        /// </summary>
        bool IsRunning { get; }

        /// <summary>
        /// Lets the machine run, or holds it.
        /// </summary>
        /// <param name="run">
        /// True to run.
        /// </param>
        void SetRunning(bool run);

        /// <summary>
        /// Does the work between two slices of the machine and returns when it is done. Called again
        /// from inside the work, or by the machine's own thread during a slice, it does it at once.
        /// </summary>
        /// <param name="work">
        /// The work.
        /// </param>
        void RunBetweenSlices(DapMachineWork work);
    }
}
