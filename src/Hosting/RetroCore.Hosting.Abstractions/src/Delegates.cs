//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Hosting.Abstractions
{
    /// <summary>
    /// Raised by <see cref="IDisplaySurface"/> immediately after a surface opens
    /// for a particular machine. Host-specific implementations trigger this as
    /// soon as the window is visible and rendering.
    /// </summary>
    /// <param name="surface">The surface that opened.</param>
    /// <param name="machine">
    /// The attached machine instance (runtime type:
    /// <c>RetroCore.Machines.Base.MachineBase</c>). Hosts that
    /// need typed access cast; the abstraction layer deliberately does not
    /// reference <c>Machines.Base</c>.
    /// </param>
    public delegate void SurfaceOpened(IDisplaySurface surface, object machine);

    /// <summary>
    /// Raised by <see cref="IDisplaySurface"/> immediately after a surface closes.
    /// </summary>
    /// <param name="surface">The surface that closed.</param>
    public delegate void SurfaceClosed(IDisplaySurface surface);

    /// <summary>
    /// Raised by <see cref="IMachineSession"/> once a machine has been fully
    /// attached: the instance is alive, its capability interfaces are queryable,
    /// and module activation has fired. The event fires exactly once per
    /// successful <see cref="IMachineSession.Attach"/> or
    /// <see cref="IMachineSession.Switch"/>.
    /// </summary>
    /// <param name="machine">The attached machine instance (runtime type: <c>MachineBase</c>).</param>
    /// <param name="entry">The catalogue entry that was attached, or <see langword="null"/> when the machine came from a direct DLL path.</param>
    public delegate void MachineAttached(object machine, MachineCatalogueEntry? entry);

    /// <summary>
    /// Raised by <see cref="IMachineSession"/> once the current machine has been
    /// detached: clocks stopped, peripherals flushed, module activation
    /// revoked. The event fires exactly once per successful
    /// <see cref="IMachineSession.Detach"/> or per
    /// <see cref="IMachineSession.Switch"/> (which fires both this and
    /// <see cref="MachineAttached"/> under an internal lock).
    /// </summary>
    /// <param name="machine">The machine that was detached.</param>
    /// <param name="entry">The catalogue entry associated with the detached machine, or <see langword="null"/> when attached via direct DLL path.</param>
    public delegate void MachineDetached(object machine, MachineCatalogueEntry? entry);

    /// <summary>
    /// Raised by <see cref="IMachineCatalogue"/> after a rescan that changes the
    /// entry set. Menu builders subscribe to rebuild their machine picker lists.
    /// </summary>
    /// <param name="catalogue">The catalogue that changed.</param>
    public delegate void CatalogueChanged(IMachineCatalogue catalogue);

    /// <summary>
    /// Raised by <see cref="ILogBridge"/> for every log entry that passes the
    /// current level filter. Subscribers render the entry in their UI (REPL
    /// pane, dockable log window, stderr, file).
    /// </summary>
    /// <param name="level">Severity of the entry.</param>
    /// <param name="category">Category tag (e.g. subsystem name); may be empty.</param>
    /// <param name="message">The log message without trailing newline.</param>
    /// <param name="at">Timestamp the source captured when producing the entry.</param>
    public delegate void LogEntryReceived(LogLevel level, string category, string message, DateTimeOffset at);
}
