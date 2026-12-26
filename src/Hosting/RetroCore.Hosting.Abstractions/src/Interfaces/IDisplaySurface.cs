//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Hosting.Abstractions
{
    /// <summary>
    /// Represents the host's graphics surface for the currently attached
    /// machine. Built-in <c>display.*</c> commands and any other command that
    /// needs to open, close, or query graphics go through this interface,
    /// never through a runner-owned global callback.
    ///
    /// <para>Runner-specific implementations:
    /// <list type="bullet">
    ///   <item><description>Console runner — a null surface where
    ///     <see cref="IsAvailable"/> is <see langword="false"/> unless an
    ///     out-of-process launcher variant is registered.</description></item>
    ///   <item><description>SDL2 runner — controls the in-process SDL window;
    ///     <see cref="Open"/> brings it to front, <see cref="Close"/> hides it.</description></item>
    ///   <item><description>Avalonia runner — activates a docked control that
    ///     hosts the machine framebuffer.</description></item>
    /// </list>
    /// </para>
    /// </summary>
    public interface IDisplaySurface
    {
        /// <summary>
        /// <see langword="true"/> when this runner can display graphics at all.
        /// A console runner without an out-of-process launcher returns
        /// <see langword="false"/>; the <c>display.open</c> command reports an
        /// error in that case instead of silently doing nothing.
        /// </summary>
        bool IsAvailable { get; }

        /// <summary>
        /// <see langword="true"/> when a surface is currently visible for the
        /// attached machine. Toggled by <see cref="Open"/> and <see cref="Close"/>.
        /// </summary>
        bool IsOpen { get; }

        /// <summary>
        /// Opens (or brings to front) the graphics surface for the supplied
        /// machine. Implementations must be safe to call when the surface is
        /// already open — this is a no-op in that case.
        /// </summary>
        /// <param name="machine">The machine instance (runtime type: <c>MachineBase</c>).</param>
        void Open(object machine);

        /// <summary>
        /// Closes (or hides) the graphics surface. Safe to call when the
        /// surface is already closed.
        /// </summary>
        void Close();

        /// <summary>Raised after <see cref="Open"/> completes and the surface is rendering.</summary>
        event SurfaceOpened? OnOpened;

        /// <summary>Raised after <see cref="Close"/> completes.</summary>
        event SurfaceClosed? OnClosed;

        /// <summary>
        /// Current width of the display surface in pixels (the host
        /// window's current size, not the machine's native resolution).
        /// Returns <c>0</c> when the surface is closed / unavailable or
        /// when the implementation has no concept of a resizable window
        /// (console runner). Default is <c>0</c>; SDL / Avalonia
        /// implementations override with their live window dimensions.
        /// </summary>
        int WindowWidth => 0;

        /// <summary>Current height of the display surface in pixels. See <see cref="WindowWidth"/>.</summary>
        int WindowHeight => 0;
    }
}
