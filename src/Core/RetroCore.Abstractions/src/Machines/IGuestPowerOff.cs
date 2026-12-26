//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// Raised when the software in a machine switched the machine off.
    /// </summary>
    /// <param name="machine">The machine that was switched off.</param>
    /// <param name="reason">What switched it off, in plain words (for the host's status line).</param>
    public delegate void GuestPoweredOffHandler(object machine, string reason);

    /// <summary>
    /// A machine whose own software can switch it off: a power-off device a program writes to
    /// (the RISC-V virt board's test device), or a BIOS's power management.
    /// </summary>
    /// <remarks>
    /// <para>The machine raises <see cref="OnGuestPoweredOff"/> once, on its own thread, while it
    /// runs, and stops running. A host must not rebuild the machine from inside the handler: it
    /// notes the request and, on its own thread, puts the machine in the same state as
    /// <c>machine.poweroff</c> (switched off, still selected, nothing restarts by itself). The
    /// shared <c>GuestPowerOffWatcher</c> in <c>RetroCore.Hosting.Machines</c> does that part for
    /// both hosts.</para>
    /// <para>Added 2026-11-22 (Nuget/TODO.md item 21) so a guest power-off works the same on every
    /// machine; before, only the RISC-V machines had a flag of their own, which no host read.</para>
    /// </remarks>
    public interface IGuestPowerOff
    {
        /// <summary>
        /// Raised once when the guest switched the machine off.
        /// </summary>
        event GuestPoweredOffHandler? OnGuestPoweredOff;

        /// <summary>
        /// Gets a value indicating whether the guest has switched the machine off since its last
        /// reset.
        /// </summary>
        bool GuestPoweredOff { get; }
    }
}
