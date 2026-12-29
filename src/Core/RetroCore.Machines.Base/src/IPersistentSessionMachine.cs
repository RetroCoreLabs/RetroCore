//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Capability for machines whose entire running session can be suspended to, and resumed from, their
    /// battery-backed RAM — like a laptop that keeps its state across a power cycle. A host opts the machine
    /// in and calls <see cref="TryResumeSavedState"/> once at start-up; the machine then autosaves a
    /// restorable image periodically and on stop.
    /// </summary>
    /// <remarks>
    /// This is distinct from plain NVRAM (a few settings bytes that survive): a persistent-session machine
    /// brings the whole environment back — the running application, the RAM disk, open documents. The host
    /// contract is: after attaching the machine, set <see cref="PersistStateAcrossSessions"/> to
    /// <see langword="true"/> and call <see cref="TryResumeSavedState"/> before the first run; on exit, the
    /// usual <c>SaveNonVolatileMemory()</c> writes the final image when something changed. Off by default so unit
    /// tests never touch disk.
    /// </remarks>
    public interface IPersistentSessionMachine
    {
        /// <summary>
        /// Gets or sets whether the running session is persisted across launches. A host sets this to
        /// <see langword="true"/>; it stays <see langword="false"/> in tests so no NVRAM file is written.
        /// </summary>
        bool PersistStateAcrossSessions { get; set; }

        /// <summary>
        /// Restore the previously-saved session if one exists, leaving the machine running it; otherwise
        /// leave the machine cold-booting fresh. Call once at start-up, before the host's main run loop.
        /// </summary>
        /// <returns>
        /// <see langword="true"/> when a saved session was restored; <see langword="false"/> when there was
        /// no saved image (or it was stale) and the machine will cold-boot instead.
        /// </returns>
        bool TryResumeSavedState();
    }
}
